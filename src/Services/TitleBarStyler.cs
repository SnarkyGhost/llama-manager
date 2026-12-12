using System.Runtime.InteropServices;
using System.Windows;

namespace LlamaManager.Services;

/// <summary>
/// 调用 DWM 设置窗口标题栏颜色，使系统标题栏跟随应用主题。
/// 配合 WindowChrome 自绘标题栏，两条路径都不留白边。
/// </summary>
public static class TitleBarStyler
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_TEXT_COLOR = 36;

    /// <summary>按当前主题设置标题栏文字颜色（深色主题 → 浅色文字）。</summary>
    public static void Apply(Window window, bool dark)
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var darkMode = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

            // DWMWA_TEXT_COLOR 为 COLORREF（0x00BBGGRR）
            var textColor = dark ? 0x00F2EFE6 : 0x00201A12;
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
        }
        catch { }
    }
}
