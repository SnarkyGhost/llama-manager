using System.Diagnostics;
using System.Threading;
using System.Windows;
using LlamaManager.Services;

namespace LlamaManager;

public partial class App : System.Windows.Application
{
    private static Mutex? _mutex;
    private static bool _ownsMutex;

    /// <summary>跨实例信号：第二实例通知第一实例把主窗口恢复到前台。</summary>
    private static EventWaitHandle? _showGuiSignal;
    private const string ShowGuiSignalName = @"Local\LlamaManager_ShowGui";

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, @"Local\LlamaManager_SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            // 已有实例在运行：通知它恢复窗口，不新开实例、不弹窗
            ActivateExistingInstance();
            Shutdown();
            return;
        }

        base.OnStartup(e);

        WheelRouter.EnsureInitialized();

        // 应用上次选择的主题（跟随系统 / 深色 / 浅色）
        ThemeManager.Apply(ThemeManager.LoadTheme());

        // 取得单实例锁后才创建主窗口，避免第二个实例触发关闭确认逻辑
        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        // 监听第二实例的激活请求。
        // 不能由第二实例直接用 Win32 ShowWindow 恢复托盘隐藏的窗口：
        // 那会把 WPF 认为已隐藏的 HWND 硬拉出来，得到一个没有渲染内容的黑窗口。
        // 正确做法是让第一实例自己走 WPF 的 ShowGui 恢复流程。
        _showGuiSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowGuiSignalName);
        var listener = new Thread(() =>
        {
            while (_showGuiSignal.WaitOne())
            {
                window.Dispatcher.BeginInvoke(() => window.InvokeShowGuiForTest());
            }
        })
        { IsBackground = true };
        listener.Start();
    }

    /// <summary>通知已运行实例恢复主窗口到前台。</summary>
    private static void ActivateExistingInstance()
    {
        try
        {
            // 信号可能尚未创建（第一实例还在启动中），OpenExisting 失败时补建
            _showGuiSignal = EventWaitHandle.OpenExisting(ShowGuiSignalName);
            _showGuiSignal.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            try
            {
                _showGuiSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowGuiSignalName);
                _showGuiSignal.Set();
            }
            catch { }
        }
        catch { }

        // 窗口可见（含最小化）时直接置前台；托盘隐藏的窗口由第一实例自行恢复
        try
        {
            foreach (var proc in Process.GetProcessesByName("LlamaManager"))
            {
                if (proc.Id == Environment.ProcessId) continue;
                SingleInstance.Activate(proc.Id);
                break;
            }
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsMutex)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
        }
        _mutex?.Dispose();
        _showGuiSignal?.Dispose();
        base.OnExit(e);
    }
}
