using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using LlamaManager.Services;
using MessageBox = System.Windows.MessageBox;

namespace LlamaManager;

/// <summary>
/// 调试模式窗口：用户自由编辑命令行参数临时启动 llama-server。
/// 参数按命令行规则切分（空白分隔、双引号包裹含空格的路径），原样传给 llama-server。
/// 输出只显示在本窗口内，不写日志文件；参数与日志都不进 config。
/// 生命周期严格绑定本窗口——关闭窗口（含程序退出）时进程树一并结束。
/// </summary>
public partial class DebugLaunchWindow : Window
{
    private Process? _proc;
    private readonly StringBuilder _pending = new();
    private readonly DispatcherTimer _flushTimer;
    private bool _exiting;

    public DebugLaunchWindow(AppConfig cfg)
    {
        InitializeComponent();

        LlamaPathBox.Text = cfg.LlamaServerPath;
        ArgsBox.Text = "";   // 预设为空：由用户自行设计参数

        _flushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _flushTimer.Tick += (_, _) => FlushOutput();
    }

    private void StartDebug_Click(object sender, RoutedEventArgs e)
    {
        var exe = LlamaPathBox.Text.Trim();
        if (!File.Exists(exe))
        {
            MessageBox.Show(this, "llama-server.exe 路径不存在。", "调试模式", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var args = RouterService.SplitCommandLine(ArgsBox.Text);
        if (args.Count == 0)
        {
            MessageBox.Show(this, "启动参数为空。\n请先在左侧填写参数，例如：\n-m models\\main\\你的模型.gguf --port 8081 --ctx-size 8192",
                "调试模式", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        StopDebugProcess();

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        try { _proc = Process.Start(psi); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "启动失败：" + ex.Message, "调试模式", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var p = _proc;
        if (p is null) return;
        p.EnableRaisingEvents = true;
        p.OutputDataReceived += (_, ev) => Append(ev.Data);
        p.ErrorDataReceived += (_, ev) => Append(ev.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        p.Exited += (_, _) => OnProcExited(p);

        LogBox.Clear();
        AppendLine($"[启动] {exe}");
        AppendLine($"[参数] {string.Join(" ", args)}");
        AppendLine("────────────────────────────────────────");

        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = "运行中";
        Title = "调试模式（运行中，关闭本窗口将结束 llama-server）";
        _flushTimer.Start();
    }

    private void OnProcExited(Process p)
    {
        if (_exiting) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_proc, p)) return;
            var code = -1;
            try { code = p.ExitCode; } catch { }
            AppendLine("");
            AppendLine($"[退出] llama-server 已结束，退出码 {code}");
            StartButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            StatusText.Text = "已退出";
            Title = "调试模式";
            _flushTimer.Stop();
            FlushOutput();
        }));
    }

    private void Append(string? line)
    {
        if (line is null || _exiting) return;
        lock (_pending) _pending.Append(line).Append('\n');
    }

    private void AppendLine(string line)
    {
        lock (_pending) _pending.Append(line).Append('\n');
        FlushOutput();
    }

    /// <summary>把后台线程收到的输出批量搬到界面（一次性追加，避免逐行刷新卡顿）。</summary>
    private void FlushOutput()
    {
        string chunk;
        lock (_pending)
        {
            if (_pending.Length == 0) return;
            chunk = _pending.ToString();
            _pending.Clear();
        }

        var atEnd = LogBox.CaretIndex >= LogBox.Text.Length - 1;
        LogBox.AppendText(chunk);
        if (LogBox.Text.Length > 120_000) LogBox.Text = LogBox.Text[^100_000..];
        if (atEnd) LogBox.ScrollToEnd();
    }

    private void StopDebug_Click(object sender, RoutedEventArgs e)
    {
        StopDebugProcess();
        StartButton.IsEnabled = true;
        StopButton.IsEnabled = false;
        StatusText.Text = "已停止";
        Title = "调试模式";
        _flushTimer.Stop();
        FlushOutput();
    }

    private void StopDebugProcess()
    {
        _flushTimer.Stop();
        if (_proc is { HasExited: false })
        {
            try { _proc.Kill(entireProcessTree: true); } catch { }
            try { _proc.WaitForExit(5000); } catch { }
        }
        try { _proc?.Dispose(); } catch { }
        _proc = null;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _exiting = true;
        StopDebugProcess();
    }
}
