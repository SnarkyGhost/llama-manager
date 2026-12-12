using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using ComboBox = System.Windows.Controls.ComboBox;

namespace LlamaManager.Services;

/// <summary>
/// 全局鼠标滚轮路由：
/// - 垂直滚动最近的 ScrollViewer，焦点在滚动条上也不失效；
/// - Shift+滚轮横向滚动；
/// - 未展开的 ComboBox 不接收滚轮改值，改为滚动页面。
/// </summary>
public static class WheelRouter
{
    private static bool _initialized;

    public static void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        EventManager.RegisterClassHandler(
            typeof(Window),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnPreviewMouseWheel),
            handledEventsToo: true);
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        if (e.OriginalSource is not DependencyObject source) return;

        var scroll = FindVerticalScroller(source);
        if (scroll is null) return;

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            var horizontal = FindHorizontalScroller(source);
            if (horizontal is null) return;
            horizontal.ScrollToHorizontalOffset(horizontal.HorizontalOffset - e.Delta);
            e.Handled = true;
            return;
        }

        // 下拉框未展开时，滚轮只滚页面；展开时交给弹层自己滚动选项。
        if (FindAncestor<ComboBox>(source) is { IsDropDownOpen: false })
        {
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta);
            e.Handled = true;
            return;
        }

        scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private static ScrollViewer? FindVerticalScroller(DependencyObject start)
    {
        var current = start;
        while (current is not null)
        {
            if (current is ScrollViewer sv && sv.ScrollableHeight > 0) return sv;
            current = GetParent(current);
        }
        return null;
    }

    private static ScrollViewer? FindHorizontalScroller(DependencyObject start)
    {
        var current = start;
        while (current is not null)
        {
            if (current is ScrollViewer sv && sv.ScrollableWidth > 0) return sv;
            current = GetParent(current);
        }
        return null;
    }

    private static T? FindAncestor<T>(DependencyObject? start) where T : DependencyObject
    {
        var current = start;
        while (current is not null)
        {
            if (current is T match) return match;
            current = GetParent(current);
        }
        return null;
    }

    private static DependencyObject? GetParent(DependencyObject current)
    {
        if (current is Visual or Visual3D)
            return VisualTreeHelper.GetParent(current);
        if (current is FrameworkContentElement content)
            return content.Parent;
        return LogicalTreeHelper.GetParent(current);
    }
}
