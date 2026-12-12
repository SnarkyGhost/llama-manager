using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace LlamaManager.Services;

/// <summary>
/// 当前 llama-server 实际支持的参数键集合。
/// 来源是 --help 的真实输出，而不是程序内写死的清单。
/// </summary>
public sealed class LlamaCapabilities
{
    public bool Available { get; init; }
    public string Version { get; init; } = "";
    public IReadOnlySet<string> Keys { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public string? Error { get; init; }

    public bool Supports(string key) => Keys.Contains(key);

    public static LlamaCapabilities Unavailable(string error) => new()
    {
        Available = false,
        Error = error
    };

    /// <summary>
    /// 从 --help 文本解析长选项。只收 --long-name，不接受短选项。
    /// 解析故意略宽：帮助文本里出现的 --xxx 都视为可用键。
    /// </summary>
    public static LlamaCapabilities ParseHelp(string help, string version = "")
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (help ?? "").Split('\n'))
        {
            foreach (Match m in Regex.Matches(line, @"--([a-zA-Z0-9][a-zA-Z0-9_-]*)"))
                keys.Add(m.Groups[1].Value);
        }

        var available = keys.Count > 0;
        return new LlamaCapabilities
        {
            Available = available,
            Version = version,
            Keys = keys,
            Error = available ? null : "llama-server --help 未返回可识别的参数"
        };
    }
}

/// <summary>按 exe 路径与修改时间缓存能力探测结果。</summary>
public static class LlamaCapabilityService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static LlamaCapabilities? _cached;
    private static string _cachedPath = "";
    private static DateTime _cachedWriteTime;

    /// <summary>最近一次成功探测结果；未探测时为 null。</summary>
    public static LlamaCapabilities? Current => _cached;

    public static async Task<LlamaCapabilities> GetAsync(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return LlamaCapabilities.Unavailable("未找到 llama-server.exe");

        var full = Path.GetFullPath(exePath);
        var writeTime = File.GetLastWriteTimeUtc(full);
        if (_cached is { Available: true } &&
            string.Equals(_cachedPath, full, StringComparison.OrdinalIgnoreCase) &&
            _cachedWriteTime == writeTime)
            return _cached;

        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_cached is { Available: true } &&
                string.Equals(_cachedPath, full, StringComparison.OrdinalIgnoreCase) &&
                _cachedWriteTime == writeTime)
                return _cached;

            var help = await RunAsync(full, "--help", 8000).ConfigureAwait(false);
            if (help.TimedOut)
                return LlamaCapabilities.Unavailable("读取 llama-server --help 超时");

            var version = "";
            var versionRun = await RunAsync(full, "--version", 5000).ConfigureAwait(false);
            if (!versionRun.TimedOut)
            {
                version = (versionRun.StdOut + " " + versionRun.StdErr)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .FirstOrDefault(x => x.Length > 0) ?? "";
                if (version.Length > 160) version = version[..160];
            }

            var caps = LlamaCapabilities.ParseHelp(help.StdOut, version);
            if (caps.Available)
            {
                _cached = caps;
                _cachedPath = full;
                _cachedWriteTime = writeTime;
            }
            return caps;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<(string StdOut, string StdErr, bool TimedOut)> RunAsync(
        string exe, string arg, int timeoutMs)
    {
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add(arg);

            using var proc = Process.Start(psi);
            if (proc is null) return ("", "", false);

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeoutMs);
            try
            {
                await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return ("", "", true);
            }

            return (await stdoutTask.ConfigureAwait(false),
                await stderrTask.ConfigureAwait(false), false);
        }
        catch (Exception ex)
        {
            return ("", ex.Message, false);
        }
    }
}

/// <summary>原始 preset 行的解析、规范化与安全校验。</summary>
public static class RawPreset
{
    public sealed record Entry(int Line, string Key, string Value);

    /// <summary>结构键：由程序维护，不允许用户在原始参数里覆盖。</summary>
    private static readonly HashSet<string> Structural = new(StringComparer.OrdinalIgnoreCase)
    {
        "version", "model", "alias", "model-draft", "mmproj", "mmproj-url",
        "lora", "control-vector", "host", "port", "api-key", "api-key-file",
        "ssl-key-file", "ssl-cert-file", "log-file", "metrics", "slots"
    };

    private static readonly HashSet<string> Managed = BuildManaged();

    private static HashSet<string> BuildManaged()
    {
        var set = new HashSet<string>(ParameterCatalog.All
            .Where(d => !string.IsNullOrWhiteSpace(d.PresetKey))
            .Select(d => d.PresetKey!), StringComparer.OrdinalIgnoreCase);
        set.UnionWith(Structural);
        return set;
    }

    /// <summary>
    /// 解析并校验。返回规范化条目；任一行非法时返回错误，不返回部分结果。
    /// </summary>
    public static (IReadOnlyList<Entry> Entries, string? Error) Parse(
        string? text, LlamaCapabilities capabilities)
    {
        var entries = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(text)) return (entries, null);

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].Trim();
            if (raw.Length == 0 || raw.StartsWith('#') || raw.StartsWith(';')) continue;

            if (raw.StartsWith('['))
                return ([], $"第 {i + 1} 行：不能包含 [section] 段头");

            var eq = raw.IndexOf('=');
            if (eq <= 0)
                return ([], $"第 {i + 1} 行：需要写成 key = value");

            var key = raw[..eq].Trim();
            var value = raw[(eq + 1)..].Trim();
            if (!Regex.IsMatch(key, @"^[a-zA-Z0-9][a-zA-Z0-9._-]*$"))
                return ([], $"第 {i + 1} 行：参数名不合法：{key}");
            if (value.Length == 0)
                return ([], $"第 {i + 1} 行：参数值不能为空：{key}");
            if (value.Contains('\n') || value.Contains('\r'))
                return ([], $"第 {i + 1} 行：参数值不能换行");

            if (Structural.Contains(key))
                return ([], $"第 {i + 1} 行：{key} 是程序维护的结构键，不能覆盖");
            if (Managed.Contains(key))
                return ([], $"第 {i + 1} 行：{key} 已有专用控件，请使用上方参数，避免重复写入");
            if (!seen.Add(key))
                return ([], $"第 {i + 1} 行：{key} 重复出现");
            if (!capabilities.Available)
                return ([], capabilities.Error ?? "无法确认当前 llama-server 支持的参数");
            if (!capabilities.Supports(key))
                return ([], $"第 {i + 1} 行：当前 llama-server 不支持 {key}");

            entries.Add(new Entry(i + 1, key, value));
        }

        return (entries, null);
    }

    /// <summary>
    /// 仅做行级规范化，不校验键是否受支持。
    /// 用于 preset 拼装；完整校验在保存和启动前执行。
    /// </summary>
    public static IReadOnlyList<Entry> ParseUnchecked(string? text)
    {
        var entries = new List<Entry>();
        if (string.IsNullOrWhiteSpace(text)) return entries;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].Trim();
            if (raw.Length == 0 || raw.StartsWith('#') || raw.StartsWith(';') || raw.StartsWith('['))
                continue;
            var eq = raw.IndexOf('=');
            if (eq <= 0) continue;
            var key = raw[..eq].Trim();
            var value = raw[(eq + 1)..].Trim();
            if (key.Length == 0 || value.Length == 0) continue;
            entries.Add(new Entry(i + 1, key, value));
        }
        return entries;
    }
}
