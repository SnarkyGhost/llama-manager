using System.Windows;
using Microsoft.Win32;

namespace LlamaManager.Services;

/// <summary>
/// 记住窗口上次的状态（位置、尺寸、最大化与否），
/// 从托盘恢复时按该状态还原，而不是固定尺寸。
/// </summary>
public sealed class WindowStateStore
{
    private const string Key = @"Software\LlamaManager\WindowState";

    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 820;
    public bool IsMaximized { get; set; }

    /// <summary>读取上次保存的状态；无记录时返回默认值。</summary>
    public static WindowStateStore Load()
    {
        var store = new WindowStateStore();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            if (key is null) return store;

            store.Left = ReadDouble(key, "Left");
            store.Top = ReadDouble(key, "Top");
            store.Width = ReadDouble(key, "Width", 1280);
            store.Height = ReadDouble(key, "Height", 820);
            store.IsMaximized = (key.GetValue("Maximized") as int? ?? 0) == 1;
        }
        catch { }
        return store;
    }

    public void Save()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            if (key is null) return;

            key.SetValue("Left", Left);
            key.SetValue("Top", Top);
            key.SetValue("Width", Width);
            key.SetValue("Height", Height);
            key.SetValue("Maximized", IsMaximized ? 1 : 0);
        }
        catch { }
    }

    /// <summary>把当前窗口状态存入。WPF 的 Left/Top/Width/Height 已是设备无关像素，
    /// 直接存取即可，缩放由 WPF 与 PerMonitorV2 感知负责换算。</summary>
    public static void Capture(Window window)
    {
        var store = new WindowStateStore
        {
            Width = window.Width,
            Height = window.Height,
            IsMaximized = window.WindowState == WindowState.Maximized
        };

        // 最大化时保存 RestoreBounds，恢复后才能还原到原尺寸
        if (window.WindowState == WindowState.Normal)
        {
            store.Left = window.Left;
            store.Top = window.Top;
        }
        else if (window.RestoreBounds is { Width: > 0, Height: > 0 } rb)
        {
            store.Left = rb.Left;
            store.Top = rb.Top;
            store.Width = rb.Width;
            store.Height = rb.Height;
        }

        store.Save();
    }

    /// <summary>把保存的状态应用到窗口（恢复前调用，避免先显示再调整造成闪烁）。</summary>
    public void RestoreTo(Window window)
    {
        // 先指定手动定位，否则 CenterScreen 会覆盖我们设置的 Left/Top
        if (!double.IsNaN(Left) || !double.IsNaN(Top))
            window.WindowStartupLocation = WindowStartupLocation.Manual;

        if (!double.IsNaN(Left)) window.Left = Left;
        if (!double.IsNaN(Top)) window.Top = Top;
        if (Width > 300) window.Width = Width;
        if (Height > 200) window.Height = Height;

        if (IsMaximized) window.WindowState = WindowState.Maximized;
    }

    private static double ReadDouble(RegistryKey key, string name, double fallback = double.NaN)
    {
        var v = key.GetValue(name);
        if (v is int i) return i;
        if (v is double d) return d;
        if (v is string s && double.TryParse(s, out var r)) return r;
        return fallback;
    }
}
