using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LlamaManager.Services;

/// <summary>
/// 右下角系统托盘常驻。菜单项：
/// 打开 GUI / 启动主力 / 启动冷备 / 停止服务 / 退出
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly TrayMenuWindow _menu;

    public TrayService(
        Action openGui,
        Action startModel,
        Action stopService,
        Action exit)
    {
        // 菜单用自绘的 vue 风格弹层（跟随主题）；
        // WinForms 的 ContextMenuStrip 是系统样式，无法换肤。
        _menu = new TrayMenuWindow(
            new[]
            {
                new TrayMenuWindow.MenuEntry("打开 GUI", openGui),
                new TrayMenuWindow.MenuEntry("启动模型…", startModel),
                new TrayMenuWindow.MenuEntry("停止服务", stopService),
                new TrayMenuWindow.MenuEntry("退出", exit, IsDanger: true)
            },
            "服务未运行",
            running: false);

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = "llama-manager",
            Visible = true,
            ContextMenuStrip = null
        };

        // 右键弹出菜单。托盘的右键消息并不保证一次物理点击只投递一次，
        // 这里加防抖，避免连续投递导致菜单反复显示（表现为闪烁）。
        var lastShowUtc = DateTime.MinValue;

        _notifyIcon.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;

            var now = DateTime.UtcNow;
            if ((now - lastShowUtc).TotalMilliseconds < 300) return;
            lastShowUtc = now;

            // 物理像素坐标 + 向上弹出：任务栏在屏幕底部，菜单应贴在图标上方
            var cursor = System.Windows.Forms.Cursor.Position;
            _menu.ShowAt(new System.Windows.Point(cursor.X, cursor.Y), above: true);
        };

        _notifyIcon.DoubleClick += (_, _) => Invoke(openGui);
    }

    /// <summary>从程序集资源加载应用图标（Resources/app.ico）。</summary>
    private static Icon LoadAppIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/LlamaManager;component/Resources/app.ico");
            var stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
            if (stream is not null)
            {
                var icon = new Icon(stream);
                stream.Dispose();
                return icon;
            }
        }
        catch { }

        // 兜底：取 exe 内嵌图标
        try
        {
            var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(exe))
            {
                var icon = Icon.ExtractAssociatedIcon(exe);
                if (icon is not null) return icon;
            }
        }
        catch { }

        return SystemIcons.Application;
    }

    public void ShowBalloon(string title, string message)
    {
        try
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = message;
            _notifyIcon.ShowBalloonTip(3000);
        }
        catch { }
    }

    public void SetText(string text)
    {
        try
        {
            _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
        }
        catch { }
    }

    /// <summary>刷新托盘菜单里的状态文案与指示灯（跟随主题）。</summary>
    public void UpdateState(string statusText, bool running)
    {
        try
        {
            _menu.MenuStatus.Text = statusText;
            _menu.MenuLamp.Fill = (System.Windows.Media.Brush)_menu.FindResource(running ? "GreenBrush" : "MutedBrush");
        }
        catch { }
    }

    /// <summary>托盘回调需要切回 UI 线程。</summary>
    private static void Invoke(Action action)
    {
        try
        {
            var app = System.Windows.Application.Current;
            if (app is null) { action(); return; }
            app.Dispatcher.BeginInvoke(action);
        }
        catch { }
    }

    public void Dispose()
    {
        try { _notifyIcon.Visible = false; } catch { }
        try { _notifyIcon.Dispose(); } catch { }
        try { _menu.Close(); } catch { }
    }
}

/// <summary>
/// 单实例激活：检测到已有实例时，把它的窗口带到前台，
/// 而不是静默退出或再开一个新实例。
/// </summary>
public static class SingleInstance
{
    private delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int c);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int n);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);

    /// <summary>
    /// 把指定进程的主窗口带到前台；窗口不可见（托盘隐藏）时不做任何事。
    /// </summary>
    /// <remarks>
    /// 隐藏到托盘的窗口绝不能用 ShowWindow 强行显示：
    /// WPF 的 Hide 之后窗口内部状态仍是隐藏，硬拉出 HWND 只会得到
    /// 一个没有渲染内容的黑窗口。托盘恢复必须由第一实例自己走
    /// WPF 的 ShowGui 流程（通过跨实例信号触发）。
    /// </remarks>
    public static bool Activate(int processId)
    {
        var target = FindWindow(processId);
        if (target == IntPtr.Zero) return false;
        if (!IsWindowVisible(target)) return false;

        if (IsIconic(target)) ShowWindow(target, 9);   // SW_RESTORE：还原最小化窗口
        BringWindowToTop(target);
        SetForegroundWindow(target);
        return true;
    }

    private static IntPtr FindWindow(int processId)
    {
        IntPtr found = IntPtr.Zero;
        var pid = (uint)processId;

        EnumWindows((h, _) =>
        {
            uint wpid;
            GetWindowThreadProcessId(h, out wpid);
            if (wpid != pid) return true;

            var len = GetWindowTextLength(h);
            if (len <= 0) return true;

            var sb = new System.Text.StringBuilder(len + 2);
            GetWindowText(h, sb, sb.Capacity);
            if (!sb.ToString().Contains("llama-manager")) return true;

            found = h;
            return false;
        }, IntPtr.Zero);

        return found;
    }
}
