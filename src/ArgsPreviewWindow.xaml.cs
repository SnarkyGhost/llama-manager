using System.Text;
using System.Windows;
using System.Windows.Controls;
using LlamaManager.Services;
using MessageBox = System.Windows.MessageBox;

namespace LlamaManager;

/// <summary>
/// 「查看参数」窗口：左栏是本次启动实际会传给 llama-server 的参数（命令行 + preset），
/// 右栏逐行解释对应参数的含义。两栏行号一一对应并同步滚动。
/// </summary>
public partial class ArgsPreviewWindow : Window
{
    private bool _syncingScroll;

    public ArgsPreviewWindow(AppConfig cfg)
    {
        InitializeComponent();

        var args = RouterService.BuildRouterArgs(cfg);
        var preset = RouterService.BuildPresetPreview(cfg);

        var left = new List<string>();
        var right = new List<string>();

        // ---- 1. 命令行：成对的 "--flag 值" 合成一行 ----
        for (var i = 0; i < args.Count; i++)
        {
            var flag = args[i];
            if (flag.StartsWith("--") && i + 1 < args.Count && !args[i + 1].StartsWith("--"))
            {
                left.Add($"{flag} {args[i + 1]}");
                right.Add(ArgsExplain.ForFlag(flag));
                i++;
            }
            else
            {
                left.Add(flag);
                right.Add(ArgsExplain.ForFlag(flag));
            }
        }

        left.Add("");
        right.Add("");

        // ---- 2. preset 文件内容 ----
        foreach (var raw in preset.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            left.Add(line);

            if (line.StartsWith('['))
                right.Add("preset：一个模型条目的开始，方括号内是模型 Id（加载/卸载接口用）");
            else if (line.Trim().Length == 0)
                right.Add("");
            else
                right.Add(ArgsExplain.ForPresetKey(line.Split('=')[0].Trim()));
        }

        ArgsBox.Text = string.Join(Environment.NewLine, left);
        ExplainBox.Text = string.Join(Environment.NewLine, right);

        // 两栏同步滚动：任一栏滚动时把另一栏滚到同样的垂直位置
        ArgsBox.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnArgsScroll));
        ExplainBox.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnExplainScroll));
    }

    private void OnArgsScroll(object sender, ScrollChangedEventArgs e)
    {
        if (_syncingScroll) return;
        _syncingScroll = true;
        try { ExplainBox.ScrollToVerticalOffset(e.VerticalOffset); }
        finally { _syncingScroll = false; }
    }

    private void OnExplainScroll(object sender, ScrollChangedEventArgs e)
    {
        if (_syncingScroll) return;
        _syncingScroll = true;
        try { ArgsBox.ScrollToVerticalOffset(e.VerticalOffset); }
        finally { _syncingScroll = false; }
    }

    private void CopyArgs_Click(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText(ArgsBox.Text ?? "");
        MessageBox.Show(this, "参数已复制到剪贴板。", "查看参数", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>关闭窗口。此窗口是 Show() 打开的非模态窗口，不能设 DialogResult（会抛异常导致卡死）。</summary>
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

/// <summary>llama-server 命令行与 preset 键的含义速查表。</summary>
internal static class ArgsExplain
{
    public static string ForFlag(string flag) =>
        LlamaManager.Services.ParameterCatalog.FindByFlag(flag)?.Explain ?? "（未知参数）";

    public static string ForPresetKey(string key) =>
        LlamaManager.Services.ParameterCatalog.FindByPresetKey(key)?.Explain ?? "（未登记参数，请检查参数注册表）";
}
