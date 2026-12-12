using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LlamaManager.Services;

/// <summary>
/// 窗口从托盘恢复时的平滑动画：淡入 + 轻微上浮，
/// 避免 Hide() 后 Show() 造成的生硬闪烁。
/// </summary>
public static class WindowAnimator
{
    private const double DurationSeconds = 0.18;

    /// <summary>恢复窗口：先按保存的状态摆好位置，再播放淡入动画。</summary>
    public static void Restore(Window window, WindowStateStore state)
    {
        try
        {
            RestoreCore(window, state);
        }
        catch
        {
            // 动画失败不能影响窗口可用性：至少保证窗口可见且不透明
            window.BeginAnimation(Window.OpacityProperty, null);
            window.Opacity = 1;
            if (!window.IsVisible) window.Show();
            window.Activate();
        }
    }

    private static void RestoreCore(Window window, WindowStateStore state)
    {
        var wasVisible = window.IsVisible;

        // 窗口不可见时先摆好尺寸与位置（Show 之前设置才不会有跳动）；
        // 已可见时不动几何属性，避免恢复瞬间尺寸突变。
        if (!wasVisible)
        {
            state.RestoreTo(window);
        }

        // 关键：清掉可能残留的透明度动画并把 Opacity 归位。
        // 否则窗口可能处于「可见但完全透明」的状态，表现为呼出后看不见、像是卡死。
        window.BeginAnimation(Window.OpacityProperty, null);
        window.Opacity = 1;

        if (!wasVisible)
        {
            window.Show();
        }

        window.Activate();

        var duration = TimeSpan.FromSeconds(DurationSeconds);

        // FillBehavior.Stop：动画结束后属性回到原值（Opacity=1），不会停在 0
        var opacity = new DoubleAnimation(0, 1, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

        // 轻微上浮：起点比最终位置低 8 像素
        // 注意：Window.RenderTransform 只接受 TransformGroup，
        // 直接赋 TranslateTransform 会抛 CoerceRenderTransform 异常并卡死 UI。
        var translate = new TranslateTransform(0, 8);
        var group = new TransformGroup();
        group.Children.Add(translate);
        window.RenderTransform = group;

        var move = new DoubleAnimation(8, 0, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        translate.BeginAnimation(TranslateTransform.YProperty, move);

        window.BeginAnimation(Window.OpacityProperty, opacity);
    }

    /// <summary>最小化到托盘时的淡出动画，结束后真正隐藏窗口。</summary>
    /// <summary>最小化到托盘。
    /// 注意：不能用 Opacity 淡出——系统边框（NonClientArea）不参与 WPF 动画，
    /// 会先看到内容变黑、边框最后才消失，观感很差。这里直接隐藏，不留黑闪。
    /// </summary>
    public static void Minimize(Window window)
    {
        try
        {
            // 取消可能残留的淡入动画，避免下一帧把 Opacity 拉回 0
            window.BeginAnimation(Window.OpacityProperty, null);
            window.Opacity = 1;
            window.Hide();
        }
        catch
        {
            window.Hide();
            window.Opacity = 1;
        }
    }
}
