using System.Windows;
using Microsoft.Win32;
using Application = System.Windows.Application;

namespace LlamaManager.Services;

public enum AppTheme
{
    /// <summary>跟随系统深浅色。</summary>
    System,
    Dark,
    Light
}

/// <summary>
/// 主题管理：切换深色 / 浅色 / 跟随系统。
/// 颜色定义在 Resources\Colors.Dark.xaml 与 Colors.Light.xaml，
/// 控件样式统一引用这些画刷，因此切换只需替换一个字典。
/// </summary>
public static class ThemeManager
{
    private const string DarkUri = "pack://application:,,,/LlamaManager;component/Resources/Colors.Dark.xaml";
    private const string LightUri = "pack://application:,,,/LlamaManager;component/Resources/Colors.Light.xaml";

    public static AppTheme Current { get; private set; } = AppTheme.Dark;

    /// <summary>主题切换后的通知，供界面刷新标题栏等非资源托管的部分。</summary>
    public static event Action? ThemeChanged;

    /// <summary>应用主题（含跟随系统时依据系统设置解析为具体配色）。</summary>
    public static void Apply(AppTheme theme)
    {
        Current = theme;
        var resolved = Resolve(theme);

        var app = Application.Current;
        if (app is null) return;

        var dicts = app.Resources.MergedDictionaries;
        var index = -1;
        for (var i = 0; i < dicts.Count; i++)
        {
            if (dicts[i].Source?.OriginalString?.Contains("Colors.") == true)
            {
                index = i;
                break;
            }
        }

        var uri = new Uri(resolved == AppTheme.Light ? LightUri : DarkUri);
        var newDict = new ResourceDictionary { Source = uri };

        if (index >= 0)
        {
            dicts[index] = newDict;
        }
        else
        {
            dicts.Insert(0, newDict);
        }

        ThemeChanged?.Invoke();
    }

    /// <summary>把「跟随系统」解析为具体配色。</summary>
    public static AppTheme Resolve(AppTheme theme)
    {
        if (theme != AppTheme.System) return theme;
        return IsSystemDark() ? AppTheme.Dark : AppTheme.Light;
    }

    /// <summary>读取系统是否处于深色模式（优先读应用主题，其次读注册表）。</summary>
    public static bool IsSystemDark()
    {
        try
        {
            var apps = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (apps?.GetValue("AppsUseLightTheme") is int light)
                return light == 0;
        }
        catch { }

        try
        {
            var system = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (system?.GetValue("SystemUsesLightTheme") is int sysLight)
                return sysLight == 0;
        }
        catch { }

        return true;
    }

    /// <summary>注册表持久化主题选择。</summary>
    public static void SaveTheme(AppTheme theme)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\LlamaManager");
            key?.SetValue("Theme", theme.ToString());
        }
        catch { }
    }

    /// <summary>读取上次保存的主题。</summary>
    public static AppTheme LoadTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\LlamaManager");
            if (key?.GetValue("Theme") is string s && Enum.TryParse<AppTheme>(s, out var t))
                return t;
        }
        catch { }
        return AppTheme.Dark;
    }
}
