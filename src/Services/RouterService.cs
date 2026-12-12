using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace LlamaManager.Services;

public enum ModelLoadState
{
    Unloaded,
    Loading,
    Loaded,
    Failed
}

public sealed class RouterModelInfo
{
    public string Id { get; set; } = "";
    public string[] Aliases { get; set; } = Array.Empty<string>();
    public ModelLoadState State { get; set; } = ModelLoadState.Unloaded;
    public int ContextLength { get; set; }
    public string Architecture { get; set; } = "";
}

public sealed class RouterService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(120) };
    private Process? _proc;

    public bool Running => _proc is { HasExited: false };
    public int Port { get; private set; }
    public string ApiKey { get; private set; } = "";
    public string LastError { get; private set; } = "";

    /// <summary>
    /// 每个模型最近一次 preset 实际写入的 MTP 状态描述。
    /// 这就是"启动时的真实参数"——主页 MTP 状态以此为准，而不是猜测。
    /// key = 模型 Id；value = "内嵌" / "外挂（草稿名）" / "未启用"。
    /// </summary>
    private static readonly Dictionary<string, string> SpawnedSpecDescriptions = new();

    /// <summary>取某个模型最近一次实际写入的 MTP 状态描述。</summary>
    public static string GetSpawnedSpecDescription(string modelId)
    {
        lock (SpawnedSpecDescriptions)
        {
            return SpawnedSpecDescriptions.TryGetValue(modelId, out var v) ? v : "未启用";
        }
    }

    /// <summary>llama-server 日志文件路径（router 模式与各窗口共用同一份定义）。</summary>
    public static string RouterLogPath =>
        Path.Combine(RuntimePaths.EnsureLogDirectory(), "llama-router.log");

    /// <summary>
    /// llama-server（router 模式）的命令行参数。这是命令行的唯一来源：
    /// 启动、重启与「查看参数」预览都从这里取，预览即实际。
    /// </summary>
    public static List<string> BuildRouterArgs(AppConfig cfg)
    {
        var args = new List<string>
        {
            "--models-preset", ConfigService.PresetPath,
            "--no-models-autoload",
            "--host", cfg.Host,
            "--port", cfg.Port.ToString(),
            "--api-key", cfg.ApiKey,
            "--metrics",
            "--slots"
        };
        if (cfg.MaxLoadedModelsSet)
        {
            args.Add("--models-max");
            args.Add(cfg.MaxLoadedModels.ToString());
        }
        if (cfg.MemoryMarginMiBSet)
        {
            args.Add("--models-memory-margin");
            args.Add(cfg.MemoryMarginMiB.ToString());
        }
        args.Add("--log-file");
        args.Add(RouterLogPath);
        return args;
    }

    /// <summary>把参数列表排成「每行一个参数」的文本，供预览窗口展示。</summary>
    public static string FormatArgs(IEnumerable<string> args)
    {
        var sb = new StringBuilder();
        foreach (var a in args)
        {
            // 带空格的值显示时加引号，与命令行里实际要写的写法一致
            sb.AppendLine(a.Contains(' ') ? "\"" + a + "\"" : a);
        }
        return sb.ToString();
    }

    /// <summary>
    /// 按命令行规则把一段文本切分为参数：空白分隔，双引号包裹的片段视为一个整体
    /// （用于带空格的路径），引号本身不保留。行尾的回车一并忽略。
    /// </summary>
    public static List<string> SplitCommandLine(string text)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;

        var cur = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;
        foreach (var ch in text)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (!inQuotes && (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n'))
            {
                if (hasToken)
                {
                    result.Add(cur.ToString());
                    cur.Clear();
                    hasToken = false;
                }
            }
            else
            {
                cur.Append(ch);
                hasToken = true;
            }
        }
        if (hasToken) result.Add(cur.ToString());
        return result;
    }

    /// <summary>生成 llama-server router 模式所需的 preset INI。</summary>
    public string WritePreset(AppConfig cfg)
    {
        if (AliasValidation.Validate(cfg) is { } aliasProblem)
        {
            LastError = "alias 配置冲突：" + aliasProblem;
            return "";
        }

        var dir = ConfigService.ConfigDirectory;
        Directory.CreateDirectory(dir);
        var path = ConfigService.PresetPath;

        var sb = new StringBuilder();
        sb.AppendLine("version = 1");
        sb.AppendLine();

        // 重建前清掉旧记录：已删除/已停用/已取消 draft 的模型不能残留旧状态
        lock (SpawnedSpecDescriptions)
        {
            SpawnedSpecDescriptions.Clear();
        }

        foreach (var m in cfg.Models)
        {
            if (!m.Enabled) continue;
            if (!File.Exists(m.ModelPath)) continue;

            sb.AppendLine(BuildModelSection(cfg, m, out var specDesc));
            sb.AppendLine();

            lock (SpawnedSpecDescriptions)
            {
                SpawnedSpecDescriptions[m.Id] = specDesc;
            }
        }

        File.WriteAllText(path, sb.ToString());
        return path;
    }

    /// <summary>active Profile 的 spec-type/model-draft 是否对应一个 MOE 草稿。</summary>
    private static bool ActiveDraftMoeAvailable(ModelProfile m, IReadOnlyDictionary<string, string> p)
    {
        if (!p.TryGetValue("spec-type", out var spec) || string.IsNullOrWhiteSpace(spec))
            return false;
        var hasDraft = spec.Split(',')
            .Any(x => x.Trim().StartsWith("draft-", StringComparison.OrdinalIgnoreCase));
        if (!hasDraft) return false;

        var draftPath = p.TryGetValue("model-draft", out var path) ? path : m.DraftModelPath;
        if (string.IsNullOrWhiteSpace(draftPath))
            return GgufInspector.InspectMoe(m.ModelPath).IsMoe;
        return File.Exists(draftPath) && GgufInspector.InspectMoe(draftPath).IsMoe;
    }

    /// <summary>
    /// 生成 preset 中一个模型条目的文本（不含结尾空行）。
    /// 落盘（WritePreset）与「查看参数」预览（BuildPresetPreview）共用，保证所见即所启动。
    /// specDesc 返回该模型投机解码的实际写入状态：「MTP 内嵌」/「MTP 外挂（...）」/「DFlash2（...）」/「未启用」。
    /// </summary>
    public static string BuildModelSection(AppConfig cfg, ModelProfile m, out string specDesc)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"[{m.Id}]");
        sb.AppendLine($"model = {m.ModelPath.Replace('\\', '/')}");
        if (!string.IsNullOrWhiteSpace(m.Alias)) sb.AppendLine($"alias = {m.Alias}");

        // active Profile：完全使用保存时的模型级参数，不再合并任何全局模型参数。
        if (m.ActiveParameters is not null)
        {
            var activeDraftMoeAvailable = ActiveDraftMoeAvailable(m, m.ActiveParameters);
            foreach (var (key, value) in m.ActiveParameters)
            {
                if (string.IsNullOrWhiteSpace(key) || value is null) continue;
                if (key.Equals("flash-attn", StringComparison.OrdinalIgnoreCase)) continue;
                if ((key.Equals("spec-draft-cpu-moe", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("spec-draft-n-cpu-moe", StringComparison.OrdinalIgnoreCase)) &&
                    !activeDraftMoeAvailable)
                    continue;
                sb.AppendLine($"{key} = {value}");
            }

            var hasQuantizedCache = new[] { "cache-type-k", "cache-type-v", "spec-draft-type-k", "spec-draft-type-v" }
                .Any(k => m.ActiveParameters.TryGetValue(k, out var v) && ConfigValidation.IsQuantizedCacheType(v));
            if (hasQuantizedCache) sb.AppendLine("flash-attn = on");

            specDesc = "Active: " + (m.ActiveProfileName ?? "profile");
            return sb.ToString();
        }

        var (standard, spec, specDescription) = ParameterPresetBuilder.Build(cfg, m);
        foreach (var line in standard) sb.AppendLine(line);

        // 原始 preset 是用户显式补充，放在标准参数之后、投机解码参数之前，保持既有顺序。
        foreach (var raw in RawPreset.ParseUnchecked(m.RawPreset))
            sb.AppendLine($"{raw.Key} = {raw.Value}");

        foreach (var line in spec) sb.AppendLine(line);
        specDesc = specDescription;
        return sb.ToString().TrimEnd('\r', '\n');
    }

    /// <summary>
    /// preset 文件的完整预览文本（与即将写入 config\models.ini 的内容一致）。
    /// 只读：不落盘、不改动 MTP 状态记录。
    /// </summary>
    public static string BuildPresetPreview(AppConfig cfg)
    {
        var sb = new StringBuilder();
        sb.AppendLine("version = 1");
        foreach (var m in cfg.Models)
        {
            if (!m.Enabled || !File.Exists(m.ModelPath)) continue;
            sb.AppendLine();
            sb.AppendLine(BuildModelSection(cfg, m, out _));
        }
        return sb.ToString();
    }

    /// <summary>以 router 模式启动 llama-server：单进程管理多模型，可按需加载/卸载/热切换。</summary>
    private static async Task<string?> ValidateRawPresetsAsync(AppConfig cfg)
    {
        var withRaw = cfg.Models
            .Where(m => m.Enabled && !string.IsNullOrWhiteSpace(m.RawPreset) && File.Exists(m.ModelPath))
            .ToList();
        if (withRaw.Count == 0) return null;

        var caps = await LlamaCapabilityService.GetAsync(ConfigService.ResolvePath(cfg.LlamaServerPath));
        if (!caps.Available)
            return "专家参数无法校验：" + (caps.Error ?? "无法读取 llama-server 支持列表");

        foreach (var m in withRaw)
        {
            var (_, error) = RawPreset.Parse(m.RawPreset, caps);
            if (error is not null)
                return $"{m.Name} 的专家参数有误：{error}";
        }
        return null;
    }

    public async Task<bool> StartAsync(AppConfig cfg)
    {        Stop();
        LastError = "";

        if (!File.Exists(cfg.LlamaServerPath))
        {
            LastError = "llama-server.exe 不存在";
            return false;
        }

        var rawProblem = await ValidateRawPresetsAsync(cfg);
        if (rawProblem is not null)
        {
            LastError = rawProblem;
            return false;
        }
        if (AliasValidation.Validate(cfg) is { } aliasProblem)
        {
            LastError = "alias 配置冲突：" + aliasProblem;
            return false;
        }

        WritePreset(cfg);
        var args = BuildRouterArgs(cfg);

        var psi = new ProcessStartInfo(cfg.LlamaServerPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(cfg.LlamaServerPath) ?? Environment.CurrentDirectory
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        try { _proc = Process.Start(psi); }
        catch (Exception ex) { LastError = ex.Message; return false; }

        Port = cfg.Port;
        ApiKey = cfg.ApiKey;

        for (var i = 0; i < 60; i++)
        {
            await Task.Delay(500);
            if (_proc is { HasExited: true })
            {
                LastError = $"进程退出，code {_proc.ExitCode}，详见 {RouterLogPath}";
                return false;
            }
            if (await PingAsync()) return true;
        }

        LastError = $"启动超时，详见 {RouterLogPath}";
        return false;
    }

    public void Stop()
    {
        if (_proc is { HasExited: false })
        {
            try { _proc.Kill(entireProcessTree: true); } catch { }
            try { _proc.WaitForExit(5000); } catch { }
        }
        try { _proc?.Dispose(); } catch { }
        _proc = null;
    }

    private async Task<bool> PingAsync()
    {
        try
        {
            using var resp = await _http.GetAsync($"http://127.0.0.1:{Port}/health");
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>列出 router 中所有模型及其加载状态。</summary>
    public async Task<List<RouterModelInfo>> ListAsync()
    {
        var list = new List<RouterModelInfo>();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{Port}/models");
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiKey);
            using var resp = await _http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();

            using var doc = JsonDocument.Parse(text);
            if (!doc.RootElement.TryGetProperty("data", out var data)) return list;

            foreach (var item in data.EnumerateArray())
            {
                var info = new RouterModelInfo
                {
                    Id = item.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                    ContextLength = item.TryGetProperty("context_length", out var cl) && cl.TryGetInt32(out var c) ? c : 0
                };

                if (item.TryGetProperty("aliases", out var al) && al.ValueKind == JsonValueKind.Array)
                    info.Aliases = al.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray();

                if (item.TryGetProperty("status", out var st) && st.TryGetProperty("value", out var sv))
                    info.State = sv.GetString() switch
                    {
                        "loaded" => ModelLoadState.Loaded,
                        "loading" => ModelLoadState.Loading,
                        "failed" => ModelLoadState.Failed,
                        _ => ModelLoadState.Unloaded
                    };

                list.Add(info);
            }
        }
        catch { }
        return list;
    }

    /// <summary>加载模型（router 会按需拉起对应子实例）。</summary>
    public async Task<(bool Ok, string Message)> LoadAsync(string modelId)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{Port}/models/load")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { model = modelId }), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiKey);

            using var resp = await _http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (resp.IsSuccessStatusCode) return (true, $"{modelId} 加载请求已提交");
            return (false, text);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>卸载模型，释放显存。</summary>
    /// <summary>
    /// 预热模型缓存：把 GGUF 权重读入系统文件缓存，
    /// 使后续首次加载不再受磁盘 IO 拖累。
    /// </summary>
    public static async Task<(bool Ok, string Message)> WarmCacheAsync(ModelProfile profile)
    {
        try
        {
            var paths = new List<string> { profile.ModelPath };
            if (!string.IsNullOrWhiteSpace(profile.DraftModelPath))
                paths.Add(profile.DraftModelPath);

            foreach (var path in paths)
            {
                if (!File.Exists(path))
                    return (false, $"文件不存在：{path}");

                var total = new FileInfo(path).Length;
                long read = 0;

                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.Read, 4 * 1024 * 1024, FileOptions.SequentialScan);
                var buffer = new byte[4 * 1024 * 1024];
                int n;
                while ((n = await stream.ReadAsync(buffer)) > 0)
                {
                    read += n;
                    await Task.Yield();
                }

                if (read != total)
                    return (false, $"缓存预热不完整：{Path.GetFileName(path)}");
            }

            return (true, $"{profile.Name} 缓存预热完成");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>
    /// 推理探针：连续发两次极短的生成请求，确认模型真的能算。
    /// <para>
    /// 某些配置组合（例如部分层放回内存、KV 精度调低）会出现
    /// "权重加载成功但首次推理时 CUDA 共享内存申请失败"，
    /// 子进程直接崩溃。若只看加载状态，会把这种坏状态报告成"已加载"，
    /// 用户一用才发现问题。探针用于把这种状态判为加载失败。
    /// </para>
    /// <para>
    /// 发两次而非一次：单次请求能过，但第二次请求要新建 prompt cache，
    /// 此时才可能暴露提交额度不足（bad allocation）。
    /// 真实使用中模型要经历多轮交互，只测一次容易漏判。
    /// </para>
    /// </summary>
    private async Task<(bool Ok, string Message)> ProbeInferenceAsync(ModelProfile profile)
    {
        var model = string.IsNullOrWhiteSpace(profile.Alias) ? profile.Id : profile.Alias;

        for (var round = 1; round <= 2; round++)
        {
            var (ok, msg) = await ProbeOnceAsync(model);
            if (!ok) return (false, msg);
        }

        return (true, "");
    }

    /// <summary>发一次极短的生成请求。</summary>
    private async Task<(bool Ok, string Message)> ProbeOnceAsync(string model)
    {
        try
        {
            var body = JsonSerializer.Serialize(new
            {
                model,
                messages = new[] { new { role = "user", content = "hi" } },
                max_tokens = 1,
                stream = false
            });

            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{Port}/v1/chat/completions")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiKey);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            using var resp = await _http.SendAsync(req, cts.Token);
            if (resp.IsSuccessStatusCode) return (true, "");

            var text = await resp.Content.ReadAsStringAsync();

            // 报 bad allocation 时，多半是系统提交额度不足而非模型本身有问题，
            // 直接点明可省去用户逐项排查的时间。
            if (text.Contains("bad allocation", StringComparison.OrdinalIgnoreCase))
            {
                var commit = MemoryMonitor.GetCommit();
                return (false, $"推理自检未通过：系统内存提交额度不足（{commit.Summary}）。" +
                               "请关闭占内存的程序，或在系统设置中启用页面文件后重试");
            }

            return (false, $"推理自检未通过（HTTP {(int)resp.StatusCode}）：{TrimJson(text)}");
        }
        catch (Exception ex)
        {
            return (false, $"推理自检失败：{ex.Message}");
        }
    }

    /// <summary>截取 JSON 响应中可读的错误片段，避免把整段报文塞进提示。</summary>
    private static string TrimJson(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return "无响应内容";
        return text.Length > 200 ? text[..200] + "…" : text;
    }

    public async Task<(bool Ok, string Message)> UnloadAsync(string modelId)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{Port}/models/unload")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { model = modelId }), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiKey);

            using var resp = await _http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (resp.IsSuccessStatusCode) return (true, $"{modelId} 已卸载");
            return (false, text);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>
    /// 串行热切换：先卸载其它已加载模型并等待显存释放，再加载目标模型。
    /// 显存有限时无法同时驻留多个模型，串行换入可避免显存未回收导致的失败。
    /// router 内部 make_room 与入列之间存在竞态，故对 "model limit reached" 做重试。
    /// </summary>
    public async Task<(bool Ok, string Message)> SwitchAsync(string modelId, int waitFreeMiB = 2500, int timeoutSec = 240)
    {
        var deadline = DateTime.Now.AddSeconds(timeoutSec);
        var lastMsg = "";

        while (DateTime.Now < deadline)
        {
            var list = await ListAsync();

            foreach (var m in list.Where(m => m.State == ModelLoadState.Loaded && m.Id != modelId))
            {
                var (uok, umsg) = await UnloadAsync(m.Id);
                if (!uok) return (false, "卸载旧模型失败：" + umsg);
            }

            // 等待旧模型状态真正变为 unloaded，并等待显存回收
            var ready = true;
            while (DateTime.Now < deadline)
            {
                var now = await ListAsync();
                var stillLoaded = now.Any(m => m.Id != modelId && m.State == ModelLoadState.Loaded);
                if (!stillLoaded) break;
                ready = false;
                await Task.Delay(1000);
            }
            if (!ready) continue;

            var gpu = GpuMonitor.Get();
            while (ParseUsedMiB(gpu.VramUsed) > waitFreeMiB && DateTime.Now < deadline)
            {
                await Task.Delay(1500);
                gpu = GpuMonitor.Get();
            }

            var (ok, msg) = await LoadAsync(modelId);
            if (ok) return (true, $"{modelId} 加载请求已提交");
            lastMsg = msg;

            // model limit reached 属于竞态，稍后重试
            if (!msg.Contains("model limit reached", StringComparison.OrdinalIgnoreCase))
                return (false, msg);

            await Task.Delay(2000);
        }

        return (false, lastMsg.Length > 0 ? lastMsg : "切换超时");
    }

    /// <summary>
    /// 按当前配置加载模型一次。失败只返回原因并卸载，不重试、不改写用户参数。
    /// 加载后做一次短推理探针，避免把“状态已加载但推理失败”误报为成功。
    /// CUDA 运行库检查只提示，不拦截加载。
    /// </summary>
    public async Task<(bool Ok, string Message)> LoadModelAsync(
        AppConfig cfg, ModelProfile profile, Action<string>? onProgress = null)
    {
        var warning = GpuBackendWarning(cfg, profile);
        if (warning is not null) onProgress?.Invoke("警告：" + warning);

        var (ok, msg) = await SwitchAsync(profile.Id);
        if (!ok) return (false, msg);

        var info = await WaitForLoadResultAsync(profile.Id, 90);
        if (info.State != ModelLoadState.Loaded)
            return (false, $"{profile.Name} 加载失败：{DescribeFailure(msg)}");

        var probe = await ProbeInferenceAsync(profile);
        if (!probe.Ok)
        {
            await UnloadAsync(profile.Id);
            return (false, $"{profile.Name} 加载后推理自检失败：{probe.Message}。请自行调整参数后重新加载。");
        }

        var loaded = $"{profile.Name} 已加载";
        return warning is null ? (true, loaded) : (true, loaded + "；" + warning);
    }

    /// <summary>
    /// CUDA 支持包不完整时返回提示文本；无需提示返回 null。
    /// 检查 GPU 层数大于 0 的情况；目录中没有任何 CUDA 特征文件时视为非 CUDA 构建，不提示。
    /// </summary>
    public static string? GpuBackendWarning(AppConfig cfg, ModelProfile profile)
    {
        var nglText = profile.GpuLayersOverrideText;
        if (string.IsNullOrWhiteSpace(nglText) && profile.GpuLayersOverrideSet)
            nglText = profile.GpuLayersOverride.ToString();
        if (string.IsNullOrWhiteSpace(nglText) && profile.GpuLayersOverride > 0)
            nglText = profile.GpuLayersOverride.ToString();
        if (string.IsNullOrWhiteSpace(nglText)) nglText = cfg.GpuLayersText;
        if (string.IsNullOrWhiteSpace(nglText) && cfg.GpuLayersSet)
            nglText = cfg.GpuLayers.ToString();
        if (string.IsNullOrWhiteSpace(nglText) && cfg.GpuLayers > 0)
            nglText = cfg.GpuLayers.ToString();
        if (nglText is "0") return null;
        if (!int.TryParse(nglText, out var ngl) &&
            !string.Equals(nglText, "auto", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(nglText, "all", StringComparison.OrdinalIgnoreCase))
            return null;
        if (ngl <= 0 && !string.Equals(nglText, "auto", StringComparison.OrdinalIgnoreCase)
                      && !string.Equals(nglText, "all", StringComparison.OrdinalIgnoreCase))
            return null;

        var dir = string.IsNullOrWhiteSpace(cfg.LlamaServerPath)
            ? null
            : Path.GetDirectoryName(cfg.LlamaServerPath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

        // 完整 CUDA 支持包：后端 DLL + CUDA 运行时 + cuBLAS + cuBLASLt。
        // 用通配符按版本，兼容 CUDA 12 / 13 等后缀。
        string[] cudaPrefixes = { "cudart64_", "cublas64_", "cublasLt64_" };
        var names = Directory.EnumerateFiles(dir, "*.dll")
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .ToArray();
        var cudaNames = names.Where(n =>
            n.Equals("ggml-cuda.dll", StringComparison.OrdinalIgnoreCase)
            || cudaPrefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        // 没有任何 CUDA 特征文件：CPU / Vulkan 构建，不误报。
        if (cudaNames.Length == 0) return null;

        var missing = new List<string>();
        if (!cudaNames.Any(n => n.Equals("ggml-cuda.dll", StringComparison.OrdinalIgnoreCase)))
            missing.Add("ggml-cuda.dll");
        foreach (var prefix in cudaPrefixes)
        {
            if (!cudaNames.Any(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                missing.Add(prefix + "*.dll");
        }
        if (missing.Count > 0)
            return "CUDA 支持包不完整（缺失：" + string.Join("、", missing) +
                   "），模型将按 CPU 运行；请按 deps\\llama.cpp\\README.md 从同一个官方包补齐";

        var empty = cudaNames
            .Where(n => new FileInfo(Path.Combine(dir, n)).Length == 0)
            .ToArray();
        if (empty.Length > 0)
            return "CUDA 支持包文件为空（" + string.Join("、", empty) +
                   "），模型将按 CPU 运行；请重新解压官方 CUDA 引擎包";

        var versions = cudaNames
            .Select(n =>
            {
                var dot = n.LastIndexOf(".dll", StringComparison.OrdinalIgnoreCase);
                var underline = n.LastIndexOf('_');
                if (dot <= underline + 1) return null;
                var part = n.Substring(underline + 1, dot - underline - 1);
                return int.TryParse(part, out _) ? part : null;
            })
            .Where(v => v is not null)
            .Select(v => v!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (versions.Length > 1)
            return "CUDA 支持包版本不一致（" + string.Join("、", versions) +
                   "），请从同一个官方包解压全部 DLL；当前可能按 CPU 运行";

        return null;
    }

    /// <summary>把底层报错整理成用户能看懂的原因，便于定位问题。</summary>
    private static string DescribeFailure(string raw, MemoryMonitor.CommitInfo? commit = null)
    {
        var text = (raw ?? "").Trim();

        // 推理探针失败的原因最具体（它直接来自接口响应），
        // 此时不要用日志里的 E 行覆盖它。
        if (text.StartsWith("推理自检", StringComparison.Ordinal))
            return text;

        var detail = ReadRouterLogError();
        var reason = detail ?? text;

        if (reason.Contains("out of memory", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("bad allocation", StringComparison.OrdinalIgnoreCase))
        {
            // 提交额度不足与真实显存不足的处理方式完全相反：
            // 前者要释放内存或启用页面文件，后者才该减少 GPU 层数。
            commit ??= MemoryMonitor.GetCommit();
            if (commit.IsExhausted)
                return $"系统内存提交额度不足（{commit.Summary}）。" +
                       "请关闭占内存的程序，或在系统设置中启用页面文件后重试；详见 logs\\llama-router.log";

            return "显存不足，无法为模型申请连续的显存空间。" +
                   "请关闭占用显存的程序后重试，或手动调低「GPU 层数」；详见 logs\\llama-router.log";
        }

        if (reason.Length == 0) return "未知原因，请查看 logs\\llama-router.log";
        if (reason.Contains("Invalid API Key", StringComparison.OrdinalIgnoreCase))
            return "API Key 不匹配，请检查配置中的 ApiKey";
        return reason;
    }

    /// <summary>从 router 日志尾部提取最近一条真正的错误行。</summary>
    private static string? ReadRouterLogError()
    {
        try
        {
            var logFile = RouterLogPath;
            if (!File.Exists(logFile)) return null;

            // 日志可能很大，只读末尾部分
            using var fs = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            const int tailSize = 64 * 1024;
            var length = (int)Math.Min(fs.Length, tailSize);
            fs.Seek(fs.Length - length, SeekOrigin.Begin);

            var buffer = new byte[length];
            var read = fs.Read(buffer, 0, length);
            var content = System.Text.Encoding.UTF8.GetString(buffer, 0, read);

            foreach (var line in content.Split('\n').Reverse())
            {
                var trimmed = line.Trim('\r', ' ');
                if (trimmed.Length == 0) continue;

                var idx = trimmed.IndexOf(" E ", StringComparison.Ordinal);
                if (idx < 0) continue;

                var msg = trimmed[(idx + 3)..].Trim();
                if (msg.Length == 0) continue;
                if (msg.Contains("exiting due to model loading error", StringComparison.OrdinalIgnoreCase)) continue;
                if (msg.StartsWith("llama_server:", StringComparison.Ordinal)) continue;

                return msg.Length > 200 ? msg[..200] : msg;
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// 等待模型加载结束。返回 null 表示加载成功；
    /// 返回状态为 Failed 或 Unloaded 表示加载失败（请求已提交但未能加载起来）。
    /// </summary>
    private async Task<RouterModelInfo> WaitForLoadResultAsync(string modelId, int timeoutSec)
    {
        var deadline = DateTime.Now.AddSeconds(timeoutSec);
        RouterModelInfo? last = null;
        var sawLoading = false;

        while (DateTime.Now < deadline)
        {
            last = (await ListAsync()).FirstOrDefault(m => m.Id == modelId) ?? last;
            if (last is not null)
            {
                if (last.State == ModelLoadState.Loaded) return last;                    // 成功
                if (last.State == ModelLoadState.Loading) { sawLoading = true; }
                else if (last.State == ModelLoadState.Failed) return last;                // 明确失败
                else if (last.State == ModelLoadState.Unloaded && sawLoading) return last; // 曾加载后回落到未加载
            }
            await Task.Delay(1500);
        }

        // 超时仍未加载成功：若曾进入 loading，按失败返回，便于给出明确原因；
        // 否则说明模型压根没进过加载状态，同样按失败处理。
        return last is { State: ModelLoadState.Unloaded } && sawLoading
            ? last
            : new RouterModelInfo { Id = modelId, State = ModelLoadState.Unloaded };
    }

    private static int ParseUsedMiB(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text ?? "", "[0-9]+");
        return m.Success && int.TryParse(m.Value, out var v) ? v : 0;
    }

    /// <summary>
    /// 重写 preset 并重启 router。
    /// router 在启动时读取 preset，运行中不会重新加载，
    /// 因此参数变更必须重启才生效。
    /// </summary>
    public async Task<bool> RestartWithPresetAsync(AppConfig cfg)
    {
        Stop();
        await Task.Delay(800);
        return await StartAsync(cfg);
    }

    public void Dispose()
    {
        Stop();
        _http.Dispose();
    }
}
