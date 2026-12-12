using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace LlamaManager.Services;

public sealed class GpuInfo
{
    public string Name { get; set; } = "";
    public string Util { get; set; } = "n/a";
    public string VramUsed { get; set; } = "n/a";
    public string VramTotal { get; set; } = "n/a";
    public int VramPct { get; set; }
    public string Temp { get; set; } = "n/a";
    public string Power { get; set; } = "n/a";
}

public static class MemoryMonitor
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    public static (double UsedGb, double TotalGb, int Pct) GetRam()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
        if (!GlobalMemoryStatusEx(ref status))
            return (0, 0, 0);

        var total = status.ullTotalPhys / 1024.0 / 1024.0 / 1024.0;
        var available = status.ullAvailPhys / 1024.0 / 1024.0 / 1024.0;
        var used = total - available;
        var pct = total > 0 ? (int)Math.Round(used / total * 100) : 0;
        return (Math.Round(used, 1), Math.Round(total, 1), pct);
    }

    /// <summary>
    /// 系统内存提交额度（commit limit）状况。
    /// </summary>
    /// <remarks>
    /// 物理内存空闲并不代表还有可用内存：系统还受"提交额度"限制，
    /// 即页面文件 + 物理内存的总和上限。提交额度耗尽时，
    /// 连几百 MB 的普通内存分配都会失败；而 WDDM 下申请显存失败时
    /// 驱动也需要系统内存兜底，于是错误信息表现为
    /// "out of memory"，极易被误判为显存不足。
    /// </remarks>
    public sealed class CommitInfo
    {
        /// <summary>可提交内存上限（物理内存 + 页面文件），MiB。</summary>
        public long LimitMiB { get; init; }

        /// <summary>当前尚可提交的内存，MiB。</summary>
        public long AvailableMiB { get; init; }

        /// <summary>已提交但尚未驻留（主要在页面文件中）的内存，MiB。</summary>
        public long CommittedOverPhysicalMiB { get; init; }

        /// <summary>提交额度是否已紧张到无法支撑模型加载。</summary>
        public bool IsExhausted => AvailableMiB < 2048;

        /// <summary>供界面展示的简短描述。</summary>
        public string Summary =>
            $"提交额度 {AvailableMiB}/{LimitMiB} MiB" +
            (CommittedOverPhysicalMiB > 512 ? $"，超物理内存 {CommittedOverPhysicalMiB} MiB" : "");
    }

    /// <summary>读取系统内存提交额度状况。</summary>
    public static CommitInfo GetCommit()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
        if (!GlobalMemoryStatusEx(ref status))
            return new CommitInfo();

        const long mib = 1024 * 1024;

        // ullTotalPageFile = 提交上限；ullAvailPageFile = 尚可提交量
        var limit = (long)(status.ullTotalPageFile / mib);
        var avail = (long)(status.ullAvailPageFile / mib);
        var physAvail = (long)(status.ullAvailPhys / mib);

        // 已提交但超出物理内存的部分：说明有大量内存被换出到页面文件
        var over = (long)(status.ullTotalPageFile - status.ullTotalPhys) / mib;
        if (over < 0) over = 0;

        return new CommitInfo
        {
            LimitMiB = limit,
            AvailableMiB = avail,
            CommittedOverPhysicalMiB = over
        };
    }
}

public static class GpuMonitor
{
    /// <summary>上一次成功采样的值：驱动被服务独占时，保留旧值而不是显示 n/a。</summary>��值：驱动被服务独占时，保留旧值而不是显示 n/a。</summary>
    private static GpuInfo _last = new();

    public static GpuInfo Get()
    {
        // NVML 查询在服务占用 GPU 时可能失败，最多重试两次
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var parsed = TryQuery();
            if (parsed is not null)
            {
                _last = parsed;
                return parsed;
            }

            Thread.Sleep(500);
        }

        // 采样失败：保留上一次成功的值，交由界面标注为“服务运行时不可用”
        return _last;
    }

    private static GpuInfo? TryQuery()
    {
        try
        {
            var exe = ResolveNvidiaSmi();
            if (exe is null)
            {
                Diag("未找到 nvidia-smi.exe");
                return null;
            }

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                // 必须隐藏窗口：GUI 程序启动子进程若不隐藏会闪黑框
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            };
            psi.ArgumentList.Add("--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw");
            psi.ArgumentList.Add("--format=csv,noheader,nounits");

            using var proc = Process.Start(psi);
            if (proc == null) { Diag($"Process.Start 返回 null exe={exe}"); return null; }

            // stderr 必须异步读取：同步读取会与 stdout 互相等待造成死锁
            var stderrTask = proc.StandardError.ReadToEndAsync();
            var stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(5000))
            {
                try { proc.Kill(true); } catch { }
                Diag($"进程超时未退出 pid={proc.Id}");
                return null;
            }

            var stderr = stderrTask.GetAwaiter().GetResult();
            var line = stdout.Split('\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                Diag($"stdout 为空。stderr='{stderr}' exit={proc.ExitCode}");
                return null;
            }

            var p = line.Split(',').Select(x => x.Trim()).ToArray();
            if (p.Length < 6)
            {
                Diag($"列数不足: {p.Length}，行='{line}'");
                return null;
            }

            var info = new GpuInfo
            {
                Name = p[0],
                Util = ParseNum(p[1])?.ToString("0") ?? p[1],
                VramUsed = ParseNum(p[2])?.ToString("0") ?? p[2],
                VramTotal = ParseNum(p[3])?.ToString("0") ?? p[3],
                Temp = p[4] + " C",
                Power = p[5] + " W"
            };

            var used = ParseNum(p[2]);
            var total = ParseNum(p[3]);
            if (used.HasValue && total.HasValue && total.Value > 0)
                info.VramPct = (int)Math.Round(used.Value / total.Value * 100);

            return info;
        }
        catch (Exception ex)
        {
            Diag($"异常: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>定位 nvidia-smi：优先系统目录，其次 PATH。</summary>
    private static string? ResolveNvidiaSmi()
    {
        var system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "nvidia-smi.exe");
        if (File.Exists(system)) return system;

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                var f = Path.Combine(dir.Trim(), "nvidia-smi.exe");
                if (File.Exists(f)) return f;
            }
            catch { }
        }
        return null;
    }

    /// <summary>诊断日志：便于排查 GPU 采样失败的真实原因。</summary>
    private static void Diag(string message)
    {
        try
        {
            var dir = RuntimePaths.EnsureLogDirectory();
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "gpu-diagnostic.log"),
                $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { }
    }

    private static double? ParseNum(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, "[0-9]+(?:\\.[0-9]+)?");
        return m.Success && double.TryParse(m.Value, out var v) ? v : null;
    }
}
