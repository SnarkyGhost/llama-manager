using System.Windows;
using LlamaManager.Services;

namespace LlamaManager;

/// <summary>按控件名从参数注册表统一注入 tooltip，避免标签与输入框各写一套。</summary>
public static class TooltipBinder
{
    public static void Apply(FrameworkElement root, params (string Name, string Key, string? Tooltip)[] mapping)
    {
        foreach (var (name, key, tooltip) in mapping)
        {
            if (root.FindName(name) is not FrameworkElement element) continue;
            element.ToolTip = tooltip ?? ParameterCatalog.FindByKey(key)?.Tooltip;
        }
    }
}
