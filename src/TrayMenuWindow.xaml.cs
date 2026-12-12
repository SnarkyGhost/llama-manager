using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace LlamaManager;

/// <summary>
/// 自绘弹出菜单（vue 风格，跟随主题）。
/// 供系统托盘右键菜单与主题切换菜单共用。
/// </summary>
public partial class TrayMenuWindow : Window
{
    public sealed record MenuEntry(string Label, Action Action, bool IsDanger = false, bool IsCurrent = false);

    private readonly List<MenuEntry> _entries;
    private readonly bool _showHeader;
    private bool _loaded;

    /// <summary>显示过程中的守卫：防止 ShowAt 被重入（如泵内再次收到右键消息）。</summary>
    private bool _showing;

    /// <param name="entries">菜单项。</param>
    /// <param name="statusText">头部状态文案。</param>
    /// <param name="running">头部指示灯是否为运行态。</param>
    /// <param name="showHeader">false 时隐藏头部/分隔线/作者栏，用于紧凑子菜单（如主题切换）。</param>
    public TrayMenuWindow(IEnumerable<MenuEntry> entries, string statusText, bool running, bool showHeader = true)
    {
        InitializeComponent();

        _entries = entries.ToList();
        _showHeader = showHeader;
        MenuStatus.Text = statusText;

        MenuLamp.Fill = (Brush)FindResource(running ? "GreenBrush" : "MutedBrush");

        if (!showHeader)
        {
            HeaderHost.Visibility = Visibility.Collapsed;
            SepTop.Visibility = Visibility.Collapsed;
            SepBottom.Visibility = Visibility.Collapsed;
            FooterText.Visibility = Visibility.Collapsed;
        }

        Loaded += (_, _) => { _loaded = true; };
    }

    /// <summary>
    /// 在指定物理像素坐标处弹出菜单。
    /// <para>above=true 时菜单贴在坐标点上方（任务栏在屏幕底部时用）；否则贴在下方。</para>
    /// 水平方向以坐标点为中心居中，并保证菜单完整落在工作区内。
    /// </summary>
    /// <remarks>
    /// 显示顺序必须是"先定位、后显示"：若先 Show() 再设置 Left/Top，
    /// 窗口会先在旧位置（或系统默认位置）渲染一帧，随后再跳到目标位置，
    /// 肉眼看到的就是闪烁。定位依赖的尺寸通过在隐藏状态下测量获得，
    /// 无需阻塞等待渲染。
    /// </remarks>
    public void ShowAt(Point physicalPoint, bool above = false)
    {
        // 重入守卫：显示流程未结束前忽略后续的显示请求
        if (_showing) return;
        _showing = true;

        try
        {
            // 已经可见时只重新定位：
            // 隐藏再显示会造成一次可见的消失与重现，表现为闪烁。
            // 菜单项的内容由 SetEntries 负责，位置变了才需要重排。
            if (IsVisible)
            {
                Position(physicalPoint, above);
                Activate();
                return;
            }

            BuildItems();

            // 位置已就绪，直接显示；不再使用 Opacity 过渡，避免分层窗口首帧异常
            Position(physicalPoint, above);
            Show();
            Activate();
        }
        finally
        {
            _showing = false;
        }
    }

    /// <summary>按物理像素坐标定位窗口，并保证完整落在工作区内。</summary>
    private void Position(Point physicalPoint, bool above)
    {
        // 窗口宽度固定，高度由内容决定；隐藏状态下测量不会闪烁
        var root = (FrameworkElement)Content;
        root.Measure(new System.Windows.Size(Width, double.PositiveInfinity));
        var h = root.DesiredSize.Height;
        var w = Width;

        // 鼠标/按钮坐标是物理像素，WPF 的 Left/Top 是设备无关像素（DPI 缩放下两者不相等），
        // 必须换算，否则菜单会出现明显偏移。
        var scale = GetDpiScale();
        var dip = new Point(physicalPoint.X / scale, physicalPoint.Y / scale);

        var work = SystemParameters.WorkArea;
        double left = Math.Max(work.Left + 4, Math.Min(dip.X - w / 2, work.Right - w - 4));

        double top = above ? dip.Y - h - 6 : dip.Y + 6;
        top = Math.Max(work.Top + 4, Math.Min(top, work.Bottom - h - 4));

        Left = left;
        Top = top;
    }

    /// <summary>窗口自身的 DPI 缩放比例（1.0 = 100%，1.5 = 150%）。</summary>
    private double GetDpiScale()
    {
        try
        {
            // 尚未显示时没有 PresentationSource，必须先确保 HWND 存在，
            // 再用 GetDpiForWindow 取真实 DPI；否则首次显示会按 1.0 换算而偏移。
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            var dpi = GetDpiForWindow(hwnd);
            if (dpi > 0) return dpi / 96.0;
        }
        catch { }
        return 1.0;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>替换菜单项（用于主题菜单这类条目会变化的场景）。</summary>
    /// <remarks>
    /// 菜单项变化时若窗口正可见，不重建——那会造成可见的塌缩与回弹。
    /// 下次显示时再重建即可。
    /// </remarks>
    public void SetEntries(IEnumerable<MenuEntry> entries)
    {
        _entries.Clear();
        _entries.AddRange(entries);
        if (!IsVisible) BuildItems();
    }

    private void BuildItems()
    {
        ItemsHost.Children.Clear();

        foreach (var entry in _entries)
        {
            var btn = new Button
            {
                Style = (Style)FindResource(entry.IsDanger ? "MenuItemDanger" : "MenuItem"),
                Tag = entry,
                Content = BuildContent(entry)
            };
            btn.Click += (_, _) =>
            {
                Hide();
                // 延迟到当前事件处理结束后再执行动作：
                // 动作里可能关闭本窗口（如"退出"），同步执行会在窗口事件中自毁。
                Dispatcher.BeginInvoke(new Action(entry.Action));
            };

            ItemsHost.Children.Add(btn);
        }
    }

    /// <summary>菜单项内容：当前选中项在文字前显示主题色圆点，其余留占位保证对齐。</summary>
    private UIElement BuildContent(MenuEntry entry)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };

        if (entry.IsCurrent)
        {
            panel.Children.Add(new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = (Brush)FindResource("AccentBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
        }
        else
        {
            panel.Children.Add(new Border { Width = 15 });
        }

        panel.Children.Add(new TextBlock
        {
            Text = entry.Label,
            FontWeight = entry.IsCurrent ? FontWeights.SemiBold : FontWeights.Normal
        });

        return panel;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        // 点击菜单以外的地方自动关闭。
        // 显示过程中的瞬时失活（Show/Activate 引发）不应关闭菜单，
        // 否则菜单会刚出现就被藏掉，表现为闪烁。
        if (_loaded && !_showing && IsVisible) Hide();
        base.OnDeactivated(e);
    }
}
