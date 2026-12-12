using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using LlamaManager.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace LlamaManager;

public sealed class MetricRow
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public string Detail { get; set; } = "";
}

public partial class MonitorWindow : Window
{
    private readonly AppConfig _cfg;
    private readonly RouterService _router;
    private readonly MonitorService _monitor = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    private readonly List<double> _decodeHistory = new();
    private readonly List<double> _prefillHistory = new();
    private readonly ObservableCollection<MetricRow> _slots = new();
    private readonly ObservableCollection<MetricRow> _totals = new();

    private string? _modelId;
    private string? _alias;

    public MonitorWindow(AppConfig cfg, RouterService router, string? modelId, string? alias)
    {
        InitializeComponent();

        _cfg = cfg;
        _router = router;
        _modelId = modelId;
        _alias = alias;

        SlotList.ItemsSource = _slots;
        TotalList.ItemsSource = _totals;

        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();

        // 主题切换后立即重绘曲线，否则网格线/曲线颜色停留在旧主题
        ThemeManager.ThemeChanged += DrawChart;

        Closing += (_, _) =>
        {
            _timer.Stop();
            _monitor.Dispose();
            ThemeManager.ThemeChanged -= DrawChart;
        };
    }

    private async Task RefreshAsync()
    {
        try
        {
            // 跟随当前激活模型
            var list = await _router.ListAsync();
            var loaded = list.Where(m => m.State == ModelLoadState.Loaded).ToList();
            if (loaded.Count > 0)
            {
                var pick = loaded.FirstOrDefault(m => m.Id == _modelId) ?? loaded[0];
                if (pick.Id != _modelId)
                {
                    _modelId = pick.Id;
                    _alias = pick.Aliases.FirstOrDefault() ?? pick.Id;
                }
            }

            if (_modelId is null)
            {
                StatusBadge.Text = "NO MODEL";
                StatusBadge.Foreground = (Brush)FindResource("MutedBrush");
                ModelInfo.Text = "没有已加载的模型，请先在主界面加载";
                DecodeValue.Text = "0";
                PrefillValue.Text = "0";
                ContextValue.Text = "0";
                Footer.Text = "等待模型加载";
                return;
            }

            var stats = await _monitor.QueryAsync(_cfg.Port, _cfg.ApiKey, _modelId, _alias ?? _modelId);

            StatusBadge.Text = stats.Reachable ? "RUNNING" : "OFFLINE";
            StatusBadge.Foreground = (Brush)FindResource(stats.Reachable ? "GreenTextBrush" : "RedTextBrush");
            ModelInfo.Text = $"{_alias}   |   端口 {_cfg.Port}   |   投机解码 {(stats.Speculative ? "开启" : "关闭")}";

            var decode = stats.DecodeTps ?? 0;
            var prefill = stats.PromptTps ?? 0;
            _decodeHistory.Add(decode);
            _prefillHistory.Add(prefill);
            if (_decodeHistory.Count > 60) _decodeHistory.RemoveAt(0);
            if (_prefillHistory.Count > 60) _prefillHistory.RemoveAt(0);

            DecodeValue.Text = decode.ToString("0.0");
            DecodeSub.Text = stats.Reachable ? "tok/s   生成中" : "tok/s   无数据";
            PrefillValue.Text = prefill.ToString("0.0");
            PrefillSub.Text = stats.Reachable ? "tok/s   提示处理" : "tok/s   无数据";
            ContextValue.Text = stats.ContextUsed.ToString();
            ContextSub.Text = $"位置上限 {stats.ContextSize}   KV 复用 {stats.CacheTokens}";

            _slots.Clear();
            _slots.Add(new MetricRow
            {
                Name = "槽位",
                Value = $"{stats.SlotsRunning} / {stats.SlotsTotal}",
                Detail = stats.Speculative ? "投机解码已开启" : "标准解码"
            });
            _slots.Add(new MetricRow
            {
                Name = "请求",
                Value = stats.RequestsProcessing.ToString(),
                Detail = $"排队 {stats.RequestsDeferred}"
            });
            _slots.Add(new MetricRow
            {
                Name = "生成 token",
                Value = stats.GenTokensTotal.ToString(),
                Detail = $"累计输出"
            });
            _slots.Add(new MetricRow
            {
                Name = "提示 token",
                Value = stats.PromptTokensTotal.ToString(),
                Detail = "累计输入"
            });
            if (stats.SpecAcceptRate.HasValue)
            {
                _slots.Add(new MetricRow
                {
                    Name = "MTP 接受率",
                    Value = $"{stats.SpecAcceptRate.Value:0.#}%",
                    Detail = $"草稿 {stats.SpecDraftTokens ?? 0:0} / 接受 {stats.SpecAcceptedTokens ?? 0:0}"
                });
            }

            _totals.Clear();
            _totals.Add(new MetricRow { Name = "prompt token 总计", Value = stats.PromptTokensTotal.ToString() });
            _totals.Add(new MetricRow { Name = "生成 token 总计", Value = stats.GenTokensTotal.ToString() });
            _totals.Add(new MetricRow { Name = "KV 缓存 token", Value = stats.CacheTokens.ToString() });
            _totals.Add(new MetricRow { Name = "并发槽位", Value = $"{stats.SlotsRunning} / {stats.SlotsTotal}" });
            _totals.Add(new MetricRow { Name = "投机接受率", Value = stats.SpecAcceptRate.HasValue ? $"{stats.SpecAcceptRate.Value:0.#}%" : "-" });

            var gpu = GpuMonitor.Get();
            _totals.Add(new MetricRow { Name = "GPU 利用率", Value = $"{gpu.Util}%" });
            _totals.Add(new MetricRow { Name = "GPU 显存", Value = $"{gpu.VramUsed} / {gpu.VramTotal} MiB" });

            Footer.Text = $"更新于 {DateTime.Now:HH:mm:ss}   ·   每秒刷新";

            DrawChart();
        }
        catch (Exception ex)
        {
            Footer.Text = "刷新异常：" + ex.Message;
        }
    }

    private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => DrawChart();

    private void DrawChart()
    {
        var canvas = ChartCanvas;
        canvas.Children.Clear();

        var w = canvas.ActualWidth;
        var h = canvas.ActualHeight;
        if (w < 10 || h < 10) return;

        var max = Math.Max(_decodeHistory.Count > 0 ? _decodeHistory.Max() : 0,
                            _prefillHistory.Count > 0 ? _prefillHistory.Max() : 0);
        if (max <= 0) max = 1;

        // 网格线与文字随主题配色，写死深色会在浅色主题下不可见
        var gridBrush = (Brush)FindResource("LineBrush");
        var mutedBrush = (Brush)FindResource("MutedBrush");
        var greenBrush = (Brush)FindResource("GreenBrush");
        var accentBrush = (Brush)FindResource("AccentBrush");

        for (var i = 1; i <= 3; i++)
        {
            var y = h * i / 4;
            canvas.Children.Add(new Line
            {
                X1 = 0, Y1 = y, X2 = w, Y2 = y,
                Stroke = gridBrush,
                StrokeThickness = 1
            });
        }

        void DrawSeries(IReadOnlyList<double> data, Brush stroke)
        {
            if (data.Count < 2) return;
            var poly = new Polyline
            {
                Stroke = stroke,
                StrokeThickness = 2,
                Fill = null
            };
            var step = w / 59.0;
            for (var i = 0; i < data.Count; i++)
            {
                var x = i * step;
                var y = h - (data[i] / max) * (h - 8) - 4;
                poly.Points.Add(new Point(x, y));
            }
            canvas.Children.Add(poly);
        }

        DrawSeries(_decodeHistory, greenBrush);
        DrawSeries(_prefillHistory, accentBrush);

        // 峰值标注
        var label = new TextBlock
        {
            Text = $"峰值 {max:0.0} tok/s",
            Foreground = mutedBrush,
            FontSize = 11
        };
        Canvas.SetLeft(label, 8);
        Canvas.SetTop(label, 4);
        canvas.Children.Add(label);
    }
}
