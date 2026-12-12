using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LlamaManager.Services;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;

namespace LlamaManager;

public partial class MainWindow : Window
{
    private readonly AppConfig _cfg;
    private readonly RouterService _router = new();
    private readonly MonitorService _monitor = new();
    private readonly AgentService _agent;
    private readonly TrayService _tray;
    /// <summary>主题切换菜单：复用单实例，避免每次点击都残留隐藏窗口。</summary>
    private TrayMenuWindow? _themeMenu;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

    private ModelProfile? _active;
    private readonly Dictionary<TextBox, string> _lastSaved = new();
    private readonly WindowStateStore _windowState = WindowStateStore.Load();
    private bool _exiting;
    private bool _blurBound;

    public MainWindow()
    {
        InitializeComponent();

        _cfg = ConfigService.LoadOrCreate();
        _agent = new AgentService(_cfg);

        // 读不到 dashboard.json 时生成并保存空配置：不探测 exe、不扫描模型、不填默认值。
        // default.json 不自动生成，由用户自行放入 config\ 后才作为「恢复默认」的来源。

        // 启动时清理遗留的 llama-server：主程序被强杀或崩溃时，
        // 退出流程中的进程树清理不会执行，子进程会带着日志句柄留在后台，
        // 表现为 logs 目录被占用删不掉。与"启动服务前清理"同一语义（独占使用）。
        var leftover = KillUnmanagedLlama();
        if (leftover > 0) Console.WriteLine($"已清理 {leftover} 个遗留的 llama-server 进程");

        LoadSettingsIntoUi();
        RestoreActiveProfiles();
        if (ConfigService.LastLoadError is { } loadError)
            FooterStatus.Text = "配置读取警告：" + loadError;
        BindBlurCommit();
        TooltipBinder.Apply(this,
            ("LlamaPathBox", "ui:llama-path", null),
            ("HostBox", "server:host", null),
            ("PortBox", "server:port", null),
            ("ApiKeyBox", "server:api-key", null),
            ("CtxBox", "preset:ctx-size", "默认 0 = 使用模型自带上下文；可填写正整数覆盖。"),
            ("NglBox", "preset:n-gpu-layers", "留空或 auto = 默认；0 = 纯 CPU；正整数 = 卸载层数；可填 all。"),
            ("CacheKBox", "preset:cache-type-k", "默认 f16；允许 f32/f16/bf16/f8_e4m3/q8_0/q4_0/q4_1/iq4_nl/q5_0/q5_1。"),
            ("CacheVBox", "preset:cache-type-v", "默认 f16；允许值与 K 精度相同。"),
            ("MaxModelsBox", "server:models-max", "默认 4；正整数。显存不足时加载新模型会卸载旧模型。"),
            ("MarginBox", "server:models-memory-margin", "默认 0 MiB；为新模型预留的显存余量，0≤取值。"),
            ("BatchSizeBox", "preset:batch-size", "逻辑批大小：一次批处理最多处理的 token 数；默认 2048。"),
            ("UBatchSizeBox", "preset:ubatch-size", "物理微批大小：实际计算时每批的 token 数；默认 512，必须 ≤ batch-size。"),
            ("MoeCpuLayersBox", "preset:cpu-moe", "空=不设置；0=全部 MoE 专家留在内存（CPU 执行）；N=前 N 层 MoE 专家留在内存（CPU 执行）。"),
            ("MoeCacheMibBox", "preset:moe-cache-mib", null),
            ("MoeCacheCpuShareBox", "preset:moe-cache-cpu-share", null));
        BindDenseFlag(NoKvOffloadCombo, v => _cfg.NoKvOffload = v);
        BindLoadMode(LoadModeCombo, v => _cfg.LoadMode = v);
        SplitModeCombo.SelectionChanged += (_, _) =>
        {
            _cfg.SplitMode = SplitModeValue(SplitModeCombo.SelectedIndex);
            ConfigService.Save(_cfg);
            _router.WritePreset(_cfg);
        };
        MainGpuBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(MainGpuBox,
            v => _cfg.MainGpu = v, "main-gpu", 0, int.MaxValue);
        TensorSplitBox.LostKeyboardFocus += (s, _) => CommitTensorSplitOnBlur(TensorSplitBox,
            v => _cfg.TensorSplit = v);
        NumaCombo.SelectionChanged += (_, _) =>
        {
            _cfg.Numa = NumaValue(NumaCombo.SelectedIndex);
            ConfigService.Save(_cfg);
            _router.WritePreset(_cfg);
        };
        DeviceBox.LostKeyboardFocus += (s, _) => CommitDeviceOnBlur(DeviceBox, v => _cfg.Device = v);
        NCpuFfnBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(NCpuFfnBox,
            v => _cfg.NCpuFfn = v, "n-cpu-ffn", 0, int.MaxValue);
        RopeScalingCombo.SelectionChanged += (_, _) =>
        {
            _cfg.RopeScaling = RopeScalingValue(RopeScalingCombo.SelectedIndex);
            ConfigService.Save(_cfg);
            _router.WritePreset(_cfg);
        };
        RopeScaleBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(RopeScaleBox,
            v => _cfg.RopeScale = v, "rope-scale", 0.000001, double.MaxValue);
        RopeFreqBaseBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(RopeFreqBaseBox,
            v => _cfg.RopeFreqBase = v, "rope-freq-base", 0.000001, double.MaxValue);
        RopeFreqScaleBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(RopeFreqScaleBox,
            v => _cfg.RopeFreqScale = v, "rope-freq-scale", 0.000001, double.MaxValue);
        YarnOrigCtxBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(YarnOrigCtxBox,
            v => _cfg.YarnOrigCtx = v, "yarn-orig-ctx", 0, int.MaxValue);
        YarnExtFactorBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(YarnExtFactorBox,
            v => _cfg.YarnExtFactor = v, "yarn-ext-factor", -1, double.MaxValue);
        YarnAttnFactorBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(YarnAttnFactorBox,
            v => _cfg.YarnAttnFactor = v, "yarn-attn-factor", -1, double.MaxValue);
        YarnBetaSlowBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(YarnBetaSlowBox,
            v => _cfg.YarnBetaSlow = v, "yarn-beta-slow", -1, double.MaxValue);
        YarnBetaFastBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(YarnBetaFastBox,
            v => _cfg.YarnBetaFast = v, "yarn-beta-fast", -1, double.MaxValue);
        SeedBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(SeedBox,
            v => _cfg.Seed = v, "seed", -1, int.MaxValue);
        TopKBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(TopKBox,
            v => _cfg.TopK = v, "top-k", 0, int.MaxValue);
        TopPBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(TopPBox,
            v => _cfg.TopP = v, "top-p", 0, 1);
        MinPBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(MinPBox,
            v => _cfg.MinP = v, "min-p", 0, 1);
        RepeatPenaltyBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(RepeatPenaltyBox,
            v => _cfg.RepeatPenalty = v, "repeat-penalty", 0, double.MaxValue);
        PresencePenaltyBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(PresencePenaltyBox,
            v => _cfg.PresencePenalty = v, "presence-penalty", 0, double.MaxValue);
        FrequencyPenaltyBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleRangeOnBlur(FrequencyPenaltyBox,
            v => _cfg.FrequencyPenalty = v, "frequency-penalty", 0, double.MaxValue);
        ReasoningCombo.SelectionChanged += (_, _) =>
        {
            _cfg.Reasoning = ReasoningValue(ReasoningCombo.SelectedIndex);
            ConfigService.Save(_cfg);
            _router.WritePreset(_cfg);
        };
        ReasoningFormatCombo.SelectionChanged += (_, _) =>
        {
            _cfg.ReasoningFormat = ReasoningFormatValue(ReasoningFormatCombo.SelectedIndex);
            ConfigService.Save(_cfg);
            _router.WritePreset(_cfg);
        };
        ReasoningBudgetBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(ReasoningBudgetBox,
            v => _cfg.ReasoningBudget = v, "reasoning-budget", -1, int.MaxValue);
        BindCloseBehaviorControls();
        RefreshModelList();
        RefreshConfigPath();
        UpdateThemeButton();

        _tray = new TrayService(
            openGui: ShowGui,
            startModel: () => _ = PickAndStartModelAsync(),
            stopService: StopService,
            exit: ExitApp);

        _timer.Tick += async (_, _) => await RefreshStatusAsync();
        _timer.Start();

        Closing += MainWindow_Closing;
        StateChanged += MainWindow_StateChanged;
        Loaded += (_, _) =>
        {
            TitleBarStyler.Apply(this, ThemeManager.Resolve(ThemeManager.Current) == AppTheme.Dark);
            UpdateThemeButton();
        };

        // 不自动启动服务，也不自动加载模型：完全由用户手动触发
        FooterStatus.Text = "就绪。点击“启动服务”开始。";
    }

    // ---------------------------------------------------------------- 主题

    /// <summary>切换主题：跟随系统 / 深色 / 浅色。弹出与托盘一致的 vue 风格菜单。</summary>
    private void BtnTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;

        // 复用同一个菜单实例：每次 new 会残留一个隐藏窗口（Hide 不销毁 HWND），
        // 长期使用会持续累积，并让激活/失活关系变复杂。
        _themeMenu ??= new TrayMenuWindow(
            Array.Empty<TrayMenuWindow.MenuEntry>(),
            statusText: "",
            running: false,
            showHeader: false);

        _themeMenu.SetEntries(new[]
        {
            new TrayMenuWindow.MenuEntry("跟随系统",
                () => SetTheme(AppTheme.System),
                IsCurrent: ThemeManager.Current == AppTheme.System),
            new TrayMenuWindow.MenuEntry("深色",
                () => SetTheme(AppTheme.Dark),
                IsCurrent: ThemeManager.Current == AppTheme.Dark),
            new TrayMenuWindow.MenuEntry("浅色",
                () => SetTheme(AppTheme.Light),
                IsCurrent: ThemeManager.Current == AppTheme.Light)
        });

        // 按钮底部中心（物理像素），菜单贴在其下方
        var bottomCenter = btn.PointToScreen(new Point(btn.ActualWidth / 2, btn.ActualHeight));
        _themeMenu.ShowAt(bottomCenter, above: false);
    }

    private void SetTheme(AppTheme theme)
    {
        ThemeManager.SaveTheme(theme);
        ThemeManager.Apply(theme);
        UpdateThemeButton();

        // 系统标题栏文字颜色同步跟随主题
        TitleBarStyler.Apply(this, ThemeManager.Resolve(theme) == AppTheme.Dark);
    }

    private void UpdateThemeButton()
    {
        if (BtnTheme is null) return;
        BtnTheme.Content = ThemeManager.Current switch
        {
            AppTheme.Dark => "深色",
            AppTheme.Light => "浅色",
            _ => "跟随系统"
        };
    }

    // ---------------------------------------------------------------- 标题栏按钮

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    // ---------------------------------------------------------------- 托盘

    private void ShowGui()
    {
        // 无论窗口当前是否可见，都走 Restore：
        // 它会先把 Opacity 归位并按上次状态还原尺寸位置，再播放淡入动画。
        WindowAnimator.Restore(this, _windowState);
    }

    /// <summary>供自动化验证使用：模拟托盘「打开 GUI」的调用路径。</summary>
    internal void InvokeShowGuiForTest() => ShowGui();

    /// <summary>窗口状态变化时记录（含最大化与否）。</summary>
    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (_exiting) return;
        if (WindowState == WindowState.Normal || WindowState == WindowState.Maximized)
            WindowStateStore.Capture(this);
    }

    private void ExitApp()
    {
        _exiting = true;
        _timer.Stop();
        _tray.Dispose();
        _router.Dispose();
        DeactivateAllActiveProfiles();
        _monitor.Dispose();
        try { _themeMenu?.Close(); } catch { }
        Application.Current.Shutdown();
    }

    private void StopService()
    {
        _router.Stop();
        FooterStatus.Text = "服务已停止";
        _tray.SetText("llama-manager - 服务已停止");
        _ = RefreshStatusAsync();
    }

    /// <summary>从模型清单中选择一个并加载（托盘「启动模型…」入口）。</summary>
    private async Task PickAndStartModelAsync()
    {
        if (_cfg.Models.Count == 0)
        {
            FooterStatus.Text = "模型清单为空，请先在设置页添加模型";
            _tray.ShowBalloon("llama-manager", "模型清单为空，请先在设置页添加模型。");
            return;
        }

        var win = new LoadModelWindow(_cfg, await GetLoadedIdsAsync()) { Owner = this };
        if (win.ShowDialog() != true || win.SelectedModelId is null) return;

        var profile = _cfg.Models.FirstOrDefault(m => m.Id == win.SelectedModelId);
        if (profile is null) return;
        if (!profile.Enabled)
        {
            FooterStatus.Text = "该模型已停用，请先在设置页启用";
            return;
        }

        _cfg.SelectedModelId = profile.Id;
        ConfigService.Save(_cfg);
        _router.WritePreset(_cfg);

        if (!_router.Running)
        {
            await StartRouterAsync();
            if (!_router.Running) return;
        }

        FooterStatus.Text = $"正在加载 {profile.Name}...";
        var (ok, msg) = await _router.LoadModelAsync(_cfg, profile,
            text => FooterStatus.Text = text);
        FooterStatus.Text = ok ? $"{profile.Name} 已加载" : "加载失败：" + msg;

        _active = profile;
        await WaitLoadedAsync(profile);
    }

    private async Task WaitLoadedAsync(ModelProfile profile)
    {
        for (var i = 0; i < 90; i++)
        {
            await Task.Delay(1000);
            var list = await _router.ListAsync();
            var info = list.FirstOrDefault(m => m.Id == profile.Id);
            if (info?.State == ModelLoadState.Loaded)
            {
                FooterStatus.Text = $"{profile.Name} 已就绪";
                break;
            }
            if (info?.State == ModelLoadState.Failed)
            {
                FooterStatus.Text = $"{profile.Name} 加载失败，详见日志目录 logs\\llama-router.log";
                break;
            }
        }
        await RefreshStatusAsync();
    }

    // ---------------------------------------------------------------- router

    /// <summary>空配置或关键参数缺失时拒绝启动，避免拼出 --port 0 一类无效参数。</summary>
    private string? ValidateRuntimeConfig()
    {
        if (_cfg.IsEmpty)
            return "尚未读取到配置，请先在设置页填写参数并保存";
        if (string.IsNullOrWhiteSpace(_cfg.LlamaServerPath) || !File.Exists(_cfg.LlamaServerPath))
            return "请先在设置页指定有效的 llama-server.exe 路径";
        if (string.IsNullOrWhiteSpace(_cfg.Host))
            return "请先在设置页填写 Host";
        if (_cfg.Port is <= 0 or > 65535)
            return "请先在设置页填写 1-65535 范围内的端口";
        if (_cfg.ContextSize <= 0)
            return "请先在设置页填写上下文长度";
        if (_cfg.MaxLoadedModels <= 0)
            return "请先在设置页填写最多驻留模型数";
        if (AliasValidation.Validate(_cfg) is { } aliasProblem)
            return "alias 配置冲突：" + aliasProblem;
        return null;
    }

    private async Task StartRouterAsync()
    {
        var problem = ValidateRuntimeConfig();
        if (problem is not null)
        {
            FooterStatus.Text = "无法启动：" + problem;
            return;
        }

        FooterStatus.Text = "正在启动服务...";
        KillUnmanagedLlama();

        var ok = await _router.StartAsync(_cfg);
        if (!ok)
        {
            FooterStatus.Text = "服务启动失败：" + _router.LastError;
            return;
        }

        FooterStatus.Text = $"服务已启动 · 端口 {_cfg.Port}";
        await RefreshStatusAsync();
    }

    /// <summary>清理未由本程序托管的遗留 llama-server 进程（用于接管对外端口）。</summary>
    private static int KillUnmanagedLlama()
    {
        var killed = 0;
        try
        {
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("llama-server"))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                    killed++;
                }
                catch { }
                finally { try { proc.Dispose(); } catch { } }
            }
        }
        catch { }
        return killed;
    }

    // ---------------------------------------------------------------- 视图切换

    private void NavStatus_Checked(object sender, RoutedEventArgs e)
    {
        // InitializeComponent 期间 Checked 可能先于控件字段赋值触发，这里做空值保护
        if (StatusScroll is null || SettingsScroll is null) return;

        StatusScroll.Visibility = Visibility.Visible;
        SettingsScroll.Visibility = Visibility.Collapsed;
        if (SettingsView is not null) SettingsView.Visibility = Visibility.Collapsed;
        if (BottomActionsPanel is not null) BottomActionsPanel.Visibility = Visibility.Collapsed;
    }

    private void NavSettings_Checked(object sender, RoutedEventArgs e)
    {
        if (StatusScroll is null || SettingsScroll is null) return;

        ReloadConfigFromDiskOnSettingsEntry();

        StatusScroll.Visibility = Visibility.Collapsed;
        SettingsScroll.Visibility = Visibility.Visible;
        if (SettingsView is not null) SettingsView.Visibility = Visibility.Visible;
        if (BottomActionsPanel is not null) BottomActionsPanel.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// 只在用户进入设置页时从 dashboard.json 重载配置：不后台监听、不替换 _cfg 引用。
    /// 运行中的服务不自动重启，仅重写 preset 并提示用户点「重启」应用新参数。
    /// </summary>
    private void ReloadConfigFromDiskOnSettingsEntry()
    {
        var existed = File.Exists(ConfigService.ConfigPath);
        var loaded = ConfigService.LoadOrCreate();
        ApplyLoadedConfig(loaded);
        RestoreActiveProfiles();

        LoadSettingsIntoUi();
        ApplyFocusLost();
        RefreshModelList();
        RefreshConfigPath();
        if (AliasValidation.Validate(_cfg) is { } aliasProblem)
            FooterStatus.Text = "配置警告：alias 冲突：" + aliasProblem;

        FooterStatus.Text = !existed
            ? "已进入设置页：dashboard.json 不存在，已按空配置重载"
            : _router.Running
                ? "已进入设置页：配置已从 dashboard.json 重载；服务运行中——点「重启」应用新参数"
                : "已进入设置页：配置已从 dashboard.json 重载";
    }

    // ---------------------------------------------------------------- 参数查看与调试启动

    /// <summary>查看参数：展示预计传入 llama-server 的完整参数与逐项解释。</summary>
    private void ArgsPreview_Click(object sender, RoutedEventArgs e)
    {
        var win = new ArgsPreviewWindow(_cfg) { Owner = this };
        win.Show();
    }

    private void Profiles_Click(object sender, RoutedEventArgs e)
    {
        var activeId = _active?.Id;
        var win = new ProfileWindow(_cfg, SelectedProfile, () =>
        {
            _active = activeId is null
                ? null
                : _cfg.Models.FirstOrDefault(m => m.Id == activeId);
            OnProfileStateChanged();
        }, StopSandboxService)
        { Owner = this };
        win.ShowDialog();
        RefreshModelList();
    }

    /// <summary>Profile 状态变化：先停服务，再按新的 active 层重写 preset。</summary>
    private void OnProfileStateChanged()
    {
        if (_router.Running) StopService();
        try { _router.WritePreset(_cfg); } catch { }
        UpdateSandboxLock();
        RefreshModelList();
        FooterStatus.Text = "沙盒调参状态已更新；服务已停止，请重新启动";
        _ = RefreshStatusAsync();
    }

    private bool StopSandboxService()
    {
        if (!_router.Running) return true;
        StopService();
        return !_router.Running;
    }

    /// <summary>启动时恢复崩溃/强杀遗留的 active 覆盖层。</summary>
    private void RestoreActiveProfiles()
    {
        var states = ActiveProfileStore.Load();
        if (ActiveProfileStore.LastError is { } activeError)
            FooterStatus.Text = "active 恢复警告：" + activeError;
        if (states.Count == 0) return;

        var valid = new List<ActiveProfileState>();
        foreach (var state in states)
        {
            var model = _cfg.Models.FirstOrDefault(m => m.Id == state.ModelId);
            if (model is null) continue;
            state.Alias = model.Alias;
            model.ActiveParameters = new Dictionary<string, string>(state.Parameters);
            model.ActiveProfileName = state.ProfileName;
            valid.Add(state);
        }
        try
        {
            ActiveProfileStore.Save(valid);
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "active 恢复文件写入失败：" + ex.Message;
        }
        if (valid.Count > 0)
        {
            try { _router.WritePreset(_cfg); } catch { }
            UpdateSandboxLock();
            FooterStatus.Text = "已恢复 active 沙盒调参；启动服务时将使用隔离参数";
        }
    }

    /// <summary>正常退出：服务已停止后丢弃所有 active 覆盖层并删除恢复文件。</summary>
    private void DeactivateAllActiveProfiles()
    {
        foreach (var model in _cfg.Models)
        {
            model.ActiveParameters = null;
            model.ActiveProfileName = null;
        }
        try { ActiveProfileStore.Clear(); } catch { }
        try { _router.WritePreset(_cfg); } catch { }
    }

    private void ParamSearch_Click(object sender, RoutedEventArgs e)
    {
        var query = ParamSearchBox.Text.Trim();
        if (query.Length == 0)
        {
            FooterStatus.Text = "请输入参数名，例如 yarn、top-k、tensor-split。";
            return;
        }

        var hit = Descendants<TextBlock>(SettingsScroll)
            .Where(t => t.Text.Length is > 0 and <= 48)
            .FirstOrDefault(t => t.Text.Contains(query, StringComparison.OrdinalIgnoreCase));

        if (hit is null)
        {
            FooterStatus.Text = $"设置页没有找到包含“{query}”的参数标签。";
            return;
        }

        hit.BringIntoView();
        var original = hit.Foreground;
        hit.Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush");
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        timer.Tick += (_, _) =>
        {
            hit.Foreground = original;
            timer.Stop();
        };
        timer.Start();
        FooterStatus.Text = $"已定位：{hit.Text}";
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    /// <summary>调试模式：自由编辑参数临时启动 llama-server，窗口关闭即结束进程。</summary>
    private void DebugLaunch_Click(object sender, RoutedEventArgs e)
    {
        var win = new DebugLaunchWindow(_cfg) { Owner = this };
        win.Show();
    }

    // ---------------------------------------------------------------- 模型清单

    private void RefreshModelList()
    {
        ModelList.ItemsSource = null;
        ModelList.ItemsSource = _cfg.Models;
        MoeCard.Visibility = _cfg.Models.Any(m => m.Enabled && m.IsMoe)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>刷新"配置文件"路径显示。</summary>
    private void RefreshConfigPath()
    {
        ConfigPathText.Text = "配置文件：" + ConfigService.ConfigPath;
    }

    private ModelProfile? SelectedProfile =>
        _active
        ?? _cfg.Models.FirstOrDefault(m => m.Id == _cfg.SelectedModelId)
        ?? _cfg.Models.FirstOrDefault();

    // ---------------------------------------------------------------- 操作

    private async void BtnStart_Click(object sender, RoutedEventArgs e)
    {
        if (!_router.Running)
        {
            await StartRouterAsync();
            return;
        }
        FooterStatus.Text = "服务已在运行";
    }

    private async void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        _router.Stop();
        FooterStatus.Text = "服务已停止";
        await RefreshStatusAsync();
    }

    private async void BtnRestart_Click(object sender, RoutedEventArgs e)
    {
        _router.Stop();
        await Task.Delay(500);
        await StartRouterAsync();
    }

    /// <summary>加载模型：弹出选择窗口，保存后同步配置并预热缓存；不启动服务。</summary>
    private async void BtnLoadModel_Click(object sender, RoutedEventArgs e)
    {
        var win = new LoadModelWindow(_cfg, await GetLoadedIdsAsync()) { Owner = this };
        if (win.ShowDialog() != true || win.SelectedModelId is null) return;

        var profile = _cfg.Models.FirstOrDefault(m => m.Id == win.SelectedModelId);
        if (profile is null) return;
        if (!profile.Enabled)
        {
            FooterStatus.Text = "该模型已停用，请先在设置页启用";
            return;
        }

        // 保存后立即同步配置文件与 preset
        _cfg.SelectedModelId = profile.Id;
        ConfigService.Save(_cfg);
        _router.WritePreset(_cfg);
        _active = profile;

        // 服务启动与模型加载严格独立：「加载模型」只做选择与缓存预热，
        // 绝不代启动服务；要用模型请单独点「启动服务」。
        if (!_router.Running)
        {
            var (wok, wmsg) = await RouterService.WarmCacheAsync(profile);
            FooterStatus.Text = wok
                ? $"已选择 {profile.Name}，缓存预热完成。服务未启动——需要时单独点「启动服务」。"
                : "预热失败：" + wmsg;
            await RefreshStatusAsync();
            return;
        }

        FooterStatus.Text = $"正在加载 {profile.Name}...";
        var (ok, msg) = await _router.LoadModelAsync(_cfg, profile,
            text => FooterStatus.Text = text);
        FooterStatus.Text = ok ? $"{profile.Name} 已加载" : "加载失败：" + msg;

        await RefreshStatusAsync();
    }

    /// <summary>切换模型：按钮入口，热切换到所选模型。</summary>
    private async void BtnSwitchModel_Click(object sender, RoutedEventArgs e)
    {
        var win = new LoadModelWindow(_cfg, await GetLoadedIdsAsync()) { Owner = this };
        if (win.ShowDialog() != true || win.SelectedModelId is null) return;

        var profile = _cfg.Models.FirstOrDefault(m => m.Id == win.SelectedModelId);
        if (profile is null) return;
        if (!profile.Enabled)
        {
            FooterStatus.Text = "该模型已停用，请先在设置页启用";
            return;
        }

        _cfg.SelectedModelId = profile.Id;
        ConfigService.Save(_cfg);
        _router.WritePreset(_cfg);

        if (!_router.Running)
        {
            FooterStatus.Text = $"已选择 {profile.Name}，服务未运行，点击“启动服务”生效";
            _active = profile;
            await RefreshStatusAsync();
            return;
        }

        FooterStatus.Text = $"正在切换到 {profile.Name}...";
        var (ok, msg) = await _router.LoadModelAsync(_cfg, profile,
            text => FooterStatus.Text = text);
        FooterStatus.Text = ok ? $"已切换到 {profile.Name}" : "切换失败：" + msg;

        _active = profile;
        await WaitLoadedAsync(profile);
    }

    private async Task<List<string>> GetLoadedIdsAsync()
    {
        if (!_router.Running) return new List<string>();
        var list = await _router.ListAsync();
        return list.Where(m => m.State == ModelLoadState.Loaded).Select(m => m.Id).ToList();
    }

    private async void BtnUnloadModel_Click(object sender, RoutedEventArgs e)
    {
        var profile = _active;
        if (profile is null) { FooterStatus.Text = "没有已加载的模型"; return; }

        // 先查实际状态再决定动作：卸载失败"model is not running"和
        // "模型未加载无需卸载"是两回事，不该把报错抛给用户。
        if (!_router.Running)
        {
            FooterStatus.Text = "服务未运行，无需卸载";
            return;
        }

        var info = (await _router.ListAsync()).FirstOrDefault(m => m.Id == profile.Id);
        if (info is not { State: ModelLoadState.Loaded })
        {
            FooterStatus.Text = info is { State: ModelLoadState.Loading }
                ? $"{profile.Name} 正在加载，请稍候再卸载"
                : $"{profile.Name} 未加载，无需卸载";
            return;
        }

        var (ok, msg) = await _router.UnloadAsync(profile.Id);
        FooterStatus.Text = ok ? $"{profile.Name} 已卸载，显存已释放" : "卸载失败：" + msg;
        if (ok) _active = null;

        await RefreshStatusAsync();
    }

    private async void BtnLinkAgent_Click(object sender, RoutedEventArgs e)
    {
        // 独立窗口填写链接配置，确认后保存到配置文件
        var win = new AgentLinkWindow(_cfg, _active ?? SelectedProfile) { Owner = this };
        if (win.ShowDialog() != true || !win.Saved) return;

        ConfigService.Save(_cfg);
        FooterStatus.Text = "Agent 配置已保存";

        var profile = _active ?? SelectedProfile;
        if (profile is null)
        {
            FooterStatus.Text = "尚未选择模型，请先加载模型后再链接 Agent";
            return;
        }

        var (ok, msg) = await _agent.LinkAsync(profile);
        FooterStatus.Text = ok ? msg : "链接失败：" + msg;
    }

    private void BtnOpenMonitor_Click(object sender, RoutedEventArgs e)
    {
        if (!_router.Running)
        {
            FooterStatus.Text = "请先启动服务";
            return;
        }

        try
        {
            var win = new MonitorWindow(_cfg, _router, _active?.Id, _active?.Alias);
            win.Topmost = false;
            win.Show();
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "监控窗口打开失败：" + ex.Message;
        }
    }

    // ---------------------------------------------------------------- 状态刷新

    private async Task RefreshStatusAsync()
    {
        try
        {
            // GPU 采样放到后台线程，避免在 UI 线程上同步阻塞子进程调用
            var gpu = await Task.Run(() => GpuMonitor.Get());
            var ram = MemoryMonitor.GetRam();

            // 采样回退：驱动被服务独占时 nvidia-smi 会失败，此时保留上次成功的值并标注
            var stale = gpu.VramUsed == "n/a";
            VramText.Text = stale ? "采样不可用" : $"{gpu.VramUsed} / {gpu.VramTotal} MiB";
            VramSub.Text = stale
                ? "服务运行期间驱动被独占，显存实时值不可读"
                : (gpu.Name.Length > 0 ? gpu.Name : "GPU 显存占用");
            VramBar.Value = gpu.VramPct;

            GpuText.Text = stale ? "-" : $"{gpu.Util}%";
            GpuSub.Text = stale ? "服务运行期间无法读取 GPU 状态" : $"温度 {gpu.Temp}   功耗 {gpu.Power}";
            GpuBar.Value = int.TryParse(gpu.Util, out var util) ? util : 0;

            RamText.Text = $"{ram.UsedGb:0.0} / {ram.TotalGb:0.0} GiB";
            RamSub.Text = $"系统内存占用   {ram.Pct}%";
            RamBar.Value = ram.Pct;

            if (!_router.Running)
            {
                ActiveModelName.Text = "未启动";
                ActiveModelState.Text = "未加载";
                ActiveModelState.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
                StateLamp.Fill = (System.Windows.Media.Brush)FindResource("MutedBrush");
                StateLampHalo.Fill = StateLamp.Fill;
                StateLampHalo.Opacity = 0.12;
                SetMtpLamp("投机解码：未启用", false);
                ActiveModelInfo.Text = "点击“启动服务”以 router 模式启动 llama-server";
                ResetMetrics();
                return;
            }

            var list = await _router.ListAsync();
            var loaded = list.Where(m => m.State == ModelLoadState.Loaded).ToList();

            if (_active is null && loaded.Count > 0)
            {
                _active = _cfg.Models.FirstOrDefault(m => m.Id == loaded[0].Id);
                RefreshModelList();
            }

            var profile = _active;
            if (profile is null)
            {
                ActiveModelName.Text = "未选择模型";
                ActiveModelState.Text = "未加载";
                ActiveModelState.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
                StateLamp.Fill = (System.Windows.Media.Brush)FindResource("MutedBrush");
                StateLampHalo.Fill = StateLamp.Fill;
                StateLampHalo.Opacity = 0.12;
                ActiveModelInfo.Text = _cfg.Models.Count == 0
                    ? "尚未添加模型，请到「设置」页添加模型"
                    : $"已注册 {list.Count} 个模型，点击“加载模型”开始";
                SetMtpLamp("投机解码：未启用", false);
                ResetMetrics();
                return;
            }

            var info = list.FirstOrDefault(m => m.Id == profile.Id);
            var state = info?.State ?? ModelLoadState.Unloaded;
            var online = state == ModelLoadState.Loaded;

            ActiveModelName.Text = profile.Name;

            // 状态灯四态：灰=未加载 红=失败 绿=运行 黄=警告
            // 状态文案随之变化
            var lampKey = state switch
            {
                ModelLoadState.Loaded => "GreenTextBrush",
                ModelLoadState.Loading => "AccentBrush",
                ModelLoadState.Failed => "RedTextBrush",
                _ => gpu.VramPct >= 90 ? "AccentBrush" : "MutedBrush"
            };

            var stateText = state switch
            {
                ModelLoadState.Loaded => "运行中",
                ModelLoadState.Loading => "加载中",
                ModelLoadState.Failed => "加载失败",
                _ => gpu.VramPct >= 90 ? "未加载（显存告警）" : "未加载"
            };

            ActiveModelState.Text = stateText;
            ActiveModelState.Foreground = (System.Windows.Media.Brush)FindResource(lampKey);

            // 状态灯实体颜色 + 光晕
            var lampColorKey = lampKey switch
            {
                "GreenTextBrush" => "GreenBrush",
                "RedTextBrush" => "RedBrush",
                "AccentBrush" => "AccentBrush",
                _ => "MutedBrush"
            };
            StateLamp.Fill = (System.Windows.Media.Brush)FindResource(lampColorKey);
            StateLampHalo.Fill = (System.Windows.Media.Brush)FindResource(lampColorKey);
            StateLampHalo.Opacity = state == ModelLoadState.Unloaded ? 0.12 : 0.28;

            // 托盘菜单同步：文案 + 指示灯（跟随主题）
            _tray.UpdateState($"{profile.Name} · {stateText}", state == ModelLoadState.Loaded);

            // 投机解码状态灯只反映用户选择，不再根据 GGUF 检测结果自动点亮。
            var mtpDesc = RouterService.GetSpawnedSpecDescription(profile.Id);
            var mtpOn = mtpDesc != "未启用";
            if (!mtpOn && profile.MtpMode == MtpMode.Embedded)
            {
                mtpDesc = "MTP 内嵌";
                mtpOn = true;
            }
            else if (!mtpOn && profile.MtpMode == MtpMode.External &&
                     !string.IsNullOrWhiteSpace(profile.DraftModelPath))
            {
                mtpDesc = "MTP 外挂（" + Path.GetFileNameWithoutExtension(profile.DraftModelPath) + "）";
                mtpOn = true;
            }
            else if (!mtpOn && profile.MtpMode == MtpMode.DFlash2 &&
                     !string.IsNullOrWhiteSpace(profile.DraftModelPath))
            {
                mtpDesc = "DFlash2（" + Path.GetFileNameWithoutExtension(profile.DraftModelPath) + "）";
                mtpOn = true;
            }
            SetMtpLamp("投机解码：" + mtpDesc, mtpOn);

            var loadedNames = string.Join("，", loaded.Select(m => m.Id));
            ActiveModelInfo.Text = $"{Path.GetFileName(profile.ModelPath)}   |   端口 {_cfg.Port}   |   已加载: {loadedNames}";

            if (!online) { ResetMetrics(); return; }

            var stats = await _monitor.QueryAsync(_cfg.Port, _cfg.ApiKey, profile.Id, profile.Alias);

            ContextText.Text = $"{stats.ContextUsed} / {stats.ContextSize}";
            ContextSub.Text = $"已用 / 位置上限   KV {stats.CacheTokens}";

            SlotsText.Text = $"{stats.SlotsRunning} / {stats.SlotsTotal}";
            SlotsSub.Text = stats.Speculative ? "运行中 · 投机解码已开启" : "运行中";

            SpeedText.Text = stats.DecodeTps.HasValue ? $"{stats.DecodeTps.Value:0.0} tok/s" : "-";
            SpeedSub.Text = stats.PromptTps.HasValue ? $"生成 / 预填充 {stats.PromptTps.Value:0.0}" : "生成 / 预填充";

            CacheText.Text = stats.CacheTokens.ToString();
            CacheSub.Text = $"prompt {stats.PromptTokensTotal}   gen {stats.GenTokensTotal}";

            SpecText.Text = stats.SpecAcceptRate.HasValue ? $"{stats.SpecAcceptRate.Value:0.#}%" : "-";
            SpecSub.Text = stats.SpecDraftTokens.HasValue
                ? $"草稿 {stats.SpecDraftTokens.Value:0} / 接受 {stats.SpecAcceptedTokens ?? 0:0}"
                : "投机解码接受率";

            ReqText.Text = stats.RequestsProcessing.ToString();
            ReqSub.Text = $"处理中 / 排队 {stats.RequestsDeferred}";
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "状态刷新异常：" + ex.Message;
        }
    }

    /// <summary>更新主页 MTP 状态灯：文字与灯色（绿=内嵌/外挂生效，灰=未启用）。</summary>
    private void SetMtpLamp(string text, bool on)
    {
        MtpStateText.Text = text;
        var brushKey = on ? "GreenTextBrush" : "MutedBrush";
        var lampKey = on ? "GreenBrush" : "MutedBrush";
        MtpStateText.Foreground = (System.Windows.Media.Brush)FindResource(brushKey);
        MtpLamp.Fill = (System.Windows.Media.Brush)FindResource(lampKey);
        MtpLampHalo.Fill = MtpLamp.Fill;
        MtpLampHalo.Opacity = on ? 0.28 : 0.12;
    }

    private void ResetMetrics()
    {
        ContextText.Text = "-";
        ContextSub.Text = "已用 / 位置上限";
        SlotsText.Text = "-";
        SlotsSub.Text = "运行中 / 总数";
        SpeedText.Text = "-";
        SpeedSub.Text = "生成 / 预填充";
        CacheText.Text = "-";
        CacheSub.Text = "KV 复用 token";
        SpecText.Text = "-";
        SpecSub.Text = "投机解码接受率";
        ReqText.Text = "-";
        ReqSub.Text = "处理中 / 排队";
    }

    // ---------------------------------------------------------------- 设置页

    /// <summary>是否正在从配置向界面同步。同步期间事件处理器不得写回，否则
/// 界面上的陈旧状态会反过来覆盖配置（表现为勾选被莫名还原）。</summary>
    private bool _syncingUi;

    private void LoadSettingsIntoUi()
    {
        _syncingUi = true;
        try
        {
            string Num(int value, bool isSet) => isSet ? value.ToString() : "";

            LlamaPathBox.Text = _cfg.LlamaServerPath;
            HostBox.Text = _cfg.Host;
            PortBox.Text = _cfg.Port > 0 ? _cfg.Port.ToString() : "";
            ApiKeyBox.Text = _cfg.ApiKey;
            CacheKBox.Text = _cfg.KvCacheTypeK;
            CacheVBox.Text = _cfg.KvCacheTypeV;

            BatchSizeBox.Text = Num(_cfg.BatchSize, _cfg.BatchSizeSet);
            UBatchSizeBox.Text = Num(_cfg.UBatchSize, _cfg.UBatchSizeSet);
            CtxBox.Text = Num(_cfg.ContextSize, _cfg.ContextSizeSet);
            NglBox.Text = _cfg.GpuLayersText ?? Num(_cfg.GpuLayers, _cfg.GpuLayersSet);
            ThreadsBox.Text = _cfg.Threads?.ToString() ?? "";
            ThreadsBatchBox.Text = _cfg.ThreadsBatch?.ToString() ?? "";
            NoKvOffloadCombo.SelectedIndex = FlagIndex(_cfg.NoKvOffload);
            LoadModeCombo.SelectedIndex = LoadModeIndex(_cfg.LoadMode);
            SplitModeCombo.SelectedIndex = SplitModeIndex(_cfg.SplitMode);
            MainGpuBox.Text = _cfg.MainGpu?.ToString() ?? "";
            TensorSplitBox.Text = _cfg.TensorSplit ?? "";
            NumaCombo.SelectedIndex = NumaIndex(_cfg.Numa);
            DeviceBox.Text = _cfg.Device ?? "";
            NCpuFfnBox.Text = _cfg.NCpuFfn?.ToString() ?? "";
            RopeScalingCombo.SelectedIndex = RopeScalingIndex(_cfg.RopeScaling);
            RopeScaleBox.Text = _cfg.RopeScale?.ToString("0.###") ?? "";
            RopeFreqBaseBox.Text = _cfg.RopeFreqBase?.ToString("0.###") ?? "";
            RopeFreqScaleBox.Text = _cfg.RopeFreqScale?.ToString("0.###") ?? "";
            YarnOrigCtxBox.Text = _cfg.YarnOrigCtx?.ToString() ?? "";
            YarnExtFactorBox.Text = _cfg.YarnExtFactor?.ToString("0.###") ?? "";
            YarnAttnFactorBox.Text = _cfg.YarnAttnFactor?.ToString("0.###") ?? "";
            YarnBetaSlowBox.Text = _cfg.YarnBetaSlow?.ToString("0.###") ?? "";
            YarnBetaFastBox.Text = _cfg.YarnBetaFast?.ToString("0.###") ?? "";
            MaxModelsBox.Text = Num(_cfg.MaxLoadedModels, _cfg.MaxLoadedModelsSet);
            MarginBox.Text = Num(_cfg.MemoryMarginMiB, _cfg.MemoryMarginMiBSet);
            MoeCpuLayersBox.Text = _cfg.MoeCpuLayers?.ToString() ?? "";
            MoeCacheMibBox.Text = _cfg.MoeCacheMib?.ToString() ?? "";
            MoeCacheCpuShareBox.Text = _cfg.MoeCacheCpuShare?.ToString("0.###") ?? "";
            UpdateMoeCacheState();
            SeedBox.Text = _cfg.Seed?.ToString() ?? "";
            TopKBox.Text = _cfg.TopK?.ToString() ?? "";
            TopPBox.Text = _cfg.TopP?.ToString("0.###") ?? "";
            MinPBox.Text = _cfg.MinP?.ToString("0.###") ?? "";
            RepeatPenaltyBox.Text = _cfg.RepeatPenalty?.ToString("0.###") ?? "";
            PresencePenaltyBox.Text = _cfg.PresencePenalty?.ToString("0.###") ?? "";
            FrequencyPenaltyBox.Text = _cfg.FrequencyPenalty?.ToString("0.###") ?? "";
            ReasoningCombo.SelectedIndex = ReasoningIndex(_cfg.Reasoning);
            ReasoningFormatCombo.SelectedIndex = ReasoningFormatIndex(_cfg.ReasoningFormat);
            ReasoningBudgetBox.Text = _cfg.ReasoningBudget?.ToString() ?? "";
            ClosePromptCheck.IsChecked = _cfg.ClosePromptDisabled;
            if (_cfg.CloseAction == CloseAction.Exit)
            {
                RadioCloseExit.IsChecked = true;
            }
            else
            {
                RadioCloseTray.IsChecked = true;
            }
        }
        finally
        {
            _syncingUi = false;
        }
        UpdateSandboxLock();
    }

    /// <summary>
    /// 绑定「窗口与托盘」卡片中控件的保存逻辑。
    /// 这些控件此前只被赋值显示、没有任何保存事件，用户在设置页的
    /// 勾选与选择从未写进配置——只有关闭弹窗里的选择才生效，
    /// 表现为"设置页勾选了不再提示，关闭时照样弹窗"。
    /// </summary>
    private void BindCloseBehaviorControls()
    {
        RadioCloseTray.Checked += (_, _) => SaveCloseBehavior(CloseAction.MinimizeToTray);
        RadioCloseExit.Checked += (_, _) => SaveCloseBehavior(CloseAction.Exit);
        ClosePromptCheck.Checked += (_, _) => SaveClosePrompt(true);
        ClosePromptCheck.Unchecked += (_, _) => SaveClosePrompt(false);
    }

    private void SaveCloseBehavior(CloseAction action)
    {
        // 界面同步期间的触发不是用户操作，不得写回
        if (_syncingUi) return;
        // 值相同则跳过（重复绑定或重复触发时避免多余保存）
        if (_cfg.CloseAction == action) return;

        _cfg.CloseAction = action;
        ConfigService.Save(_cfg);
        FooterStatus.Text = "关闭行为已保存";
    }

    private void SaveClosePrompt(bool disabled)
    {
        if (_syncingUi) return;
        if (_cfg.ClosePromptDisabled == disabled) return;

        _cfg.ClosePromptDisabled = disabled;
        ConfigService.Save(_cfg);
        FooterStatus.Text = disabled
            ? "已设为不再提示：以后关闭窗口直接执行所选行为"
            : "已重新启用关闭确认提示";
    }

    private void BrowseLlama_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "可执行文件|*.exe|所有文件|*.*", FileName = LlamaPathBox.Text };
        if (dlg.ShowDialog() == true) LlamaPathBox.Text = dlg.FileName;
    }

    /// <summary>添加模型：弹出编辑窗口，可指定主模型与草稿模型路径。</summary>
    private void AddModel_Click(object sender, RoutedEventArgs e)
    {
        var profile = new ModelProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "新模型",
            ModelPath = "",
            Alias = "",
            // 默认不启用 MTP：由用户在模型页按实际情况显式选择
            MtpMode = MtpMode.None,
            Enabled = true
        };

        var win = new ModelEditWindow(profile, isNew: true, cfg: _cfg) { Owner = this };
        if (win.ShowDialog() != true) return;

        if (_cfg.Models.Any(m => m.Id == profile.Id))
        {
            MessageBox.Show(this, "模型 ID 已存在。", "添加模型", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _cfg.Models.Add(profile);
        ApplyConfigChange("已添加模型 " + profile.Name);
    }

    /// <summary>编辑模型。</summary>
    private async void EditModel_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ModelProfile profile) return;

        if (profile.IsProfileActive)
        {
            EditActiveModel(profile);
            return;
        }

        var oldAlias = profile.Alias;
        var win = new ModelEditWindow(profile, isNew: false, cfg: _cfg) { Owner = this };
        if (win.ShowDialog() != true) return;

        if (!string.Equals(oldAlias, profile.Alias, StringComparison.Ordinal))
        {
            try
            {
                ParameterProfileStore.MigrateAlias(profile.Id, profile.Alias);
                var active = ActiveProfileStore.Find(profile.Id);
                if (active is not null)
                {
                    active.Alias = profile.Alias;
                    ActiveProfileStore.Upsert(active);
                }
            }
            catch (Exception ex)
            {
                FooterStatus.Text = "alias 已修改，但档案迁移失败：" + ex.Message;
            }
        }

        // 停用的模型不能继续作为当前选择，也不能继续占用显存
        if (!profile.Enabled)
        {
            if (_cfg.SelectedModelId == profile.Id) _cfg.SelectedModelId = null;
            if (_active?.Id == profile.Id) _active = null;
        }

        ApplyConfigChange("已更新模型 " + profile.Name);

        if (!profile.Enabled && _router.Running)
        {
            var (ok, _) = await _router.UnloadAsync(profile.Id);
            FooterStatus.Text = ok
                ? $"已停用并卸载模型 {profile.Name}"
                : $"模型 {profile.Name} 已停用（当前未加载）";
            await RefreshStatusAsync();
        }
    }

    /// <summary>active 沙盒下编辑模型页：改参数但不写 dashboard，保存到 active 覆盖层。</summary>
    private void EditActiveModel(ModelProfile profile)
    {
        var active = profile.ActiveParameters is not null
            ? new Dictionary<string, string>(profile.ActiveParameters)
            : new Dictionary<string, string>();
        var clone = JsonSerializer.Deserialize<ModelProfile>(JsonSerializer.Serialize(profile))
                    ?? new ModelProfile();
        clone.ActiveParameters = null;
        clone.ActiveProfileName = null;

        var win = new ModelEditWindow(clone, isNew: false, cfg: _cfg, sandboxParameters: active)
        { Owner = this };
        if (win.ShowDialog() != true) return;

        var oldParameters = profile.ActiveParameters;
        var oldName = profile.ActiveProfileName;
        profile.ActiveParameters = win.SandboxParametersAfterEdit is { } updated
            ? new Dictionary<string, string>(updated)
            : active;
        try
        {
            ActiveProfileStore.Upsert(new ActiveProfileState
            {
                ModelId = profile.Id,
                Alias = profile.Alias,
                ProfileName = profile.ActiveProfileName ?? "active",
                Parameters = new Dictionary<string, string>(profile.ActiveParameters)
            });
        }
        catch (Exception ex)
        {
            profile.ActiveParameters = oldParameters;
            profile.ActiveProfileName = oldName;
            FooterStatus.Text = "写回 active 失败：" + ex.Message;
            return;
        }

        if (_router.Running) _router.Stop();
        try { _router.WritePreset(_cfg); } catch { }
        RefreshModelList();
        FooterStatus.Text = $"沙盒调参已写回 active：{profile.ActiveProfileName}";
        _ = RefreshStatusAsync();
    }

    /// <summary>删除模型：只移除配置项，不删除 GGUF 文件。</summary>
    private void DeleteModel_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ModelProfile profile) return;

        var confirm = MessageBox.Show(this,
            $"确定要删除模型「{profile.Name}」吗？\n该操作只移除配置项，不会删除 GGUF 文件。",
            "删除模型", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var deleteProfiles = MessageBox.Show(this,
            $"是否同时删除模型「{profile.Name}」的沙盒调参档案文件？\n选择“否”将保留为孤儿档案，但不会再显示。",
            "删除沙盒调参档案", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        if (profile.IsProfileActive)
        {
            try
            {
                ActiveProfileStore.Remove(profile.Id);
            }
            catch (Exception ex)
            {
                FooterStatus.Text = "删除失败：active 恢复文件写入失败：" + ex.Message;
                return;
            }
            profile.ActiveParameters = null;
            profile.ActiveProfileName = null;
        }
        if (_router.Running) _router.Stop();

        _cfg.Models.Remove(profile);
        if (_cfg.SelectedModelId == profile.Id) _cfg.SelectedModelId = null;
        if (_active?.Id == profile.Id) _active = null;
        if (deleteProfiles) ParameterProfileStore.DeleteModelFile(profile.Id);

        ApplyConfigChange("已删除模型 " + profile.Name);
    }

    /// <summary>字符串失焦提交：空值回滚，不弹窗。</summary>
    private void CommitOnBlur(TextBox box, Action<string> apply)
    {
        var text = box.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }

        apply(text);
        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    private static int FlagIndex(bool? value) => value switch
    {
        true => 1,
        false => 2,
        _ => 0
    };

    private static bool? FlagValue(int index) => index switch
    {
        1 => true,
        2 => false,
        _ => null
    };

    private static int SplitModeIndex(string? value) => value?.ToLowerInvariant() switch
    {
        "none" => 1,
        "layer" => 2,
        "row" => 3,
        "tensor" => 4,
        _ => 0
    };

    private static string? SplitModeValue(int index) => index switch
    {
        1 => "none",
        2 => "layer",
        3 => "row",
        4 => "tensor",
        _ => null
    };

    private static int NumaIndex(string? value) => value?.ToLowerInvariant() switch
    {
        "distribute" => 1,
        "isolate" => 2,
        "numactl" => 3,
        _ => 0
    };

    private static string? NumaValue(int index) => index switch
    {
        1 => "distribute",
        2 => "isolate",
        3 => "numactl",
        _ => null
    };

    private static int RopeScalingIndex(string? value) => value?.ToLowerInvariant() switch
    {
        "none" => 1,
        "linear" => 2,
        "yarn" => 3,
        _ => 0
    };

    private static string? RopeScalingValue(int index) => index switch
    {
        1 => "none",
        2 => "linear",
        3 => "yarn",
        _ => null
    };

    private static int ReasoningIndex(string? value) => value?.ToLowerInvariant() switch
    {
        "auto" => 1,
        "on" => 2,
        "off" => 3,
        _ => 0
    };

    private static string? ReasoningValue(int index) => index switch
    {
        1 => "auto",
        2 => "on",
        3 => "off",
        _ => null
    };

    private static int ReasoningFormatIndex(string? value) => value?.ToLowerInvariant() switch
    {
        "auto" => 1,
        "none" => 2,
        "deepseek" => 3,
        "deepseek-legacy" => 4,
        _ => 0
    };

    private static string? ReasoningFormatValue(int index) => index switch
    {
        1 => "auto",
        2 => "none",
        3 => "deepseek",
        4 => "deepseek-legacy",
        _ => null
    };

    private void CommitNullableDoubleRangeOnBlur(TextBox box, Action<double?> apply,
        string field, double min, double max)
    {
        var text = box.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            apply(null);
        }
        else if (!double.TryParse(text, System.Globalization.NumberStyles.Float,
                     System.Globalization.CultureInfo.InvariantCulture, out var value) ||
                 double.IsNaN(value) || double.IsInfinity(value) || value < min || value > max)
        {
            MessageBox.Show(this, $"{field} 的合理取值范围：{min}≤取值≤{max}。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        else
        {
            apply(value);
        }

        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    private void CommitDeviceOnBlur(TextBox box, Action<string?> apply)
    {
        var text = box.Text.Trim();
        if (text.Any(char.IsControl) || text.Contains('[') || text.Contains(']') || text.Contains('='))
        {
            MessageBox.Show(this, "device 不能包含换行、控制字符、方括号或等号。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        apply(string.IsNullOrWhiteSpace(text) ? null : text);
        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    private static bool TryNormalizeTensorSplit(string text, out string? value)
    {
        value = null;
        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Length != text.Split(',').Length) return false;
        var anyPositive = false;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var number) ||
                number < 0 || double.IsNaN(number) || double.IsInfinity(number))
                return false;
            if (number > 0) anyPositive = true;
        }
        if (!anyPositive) return false;
        value = string.Join(",", parts);
        return true;
    }

    private void CommitTensorSplitOnBlur(TextBox box, Action<string?> apply)
    {
        var text = box.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            apply(null);
        }
        else if (!TryNormalizeTensorSplit(text, out var value))
        {
            MessageBox.Show(this, "tensor-split 需为逗号分隔的非负数，至少一个大于 0，例如 3,1。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        else
        {
            apply(value);
        }

        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    private void BindLoadMode(System.Windows.Controls.ComboBox combo, Action<string?> apply)
    {
        combo.SelectionChanged += (_, _) =>
        {
            apply(LoadModeValue(combo.SelectedIndex));
            ConfigService.Save(_cfg);
            _router.WritePreset(_cfg);
        };
    }

    private static int LoadModeIndex(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "auto" => 1,
        "none" => 2,
        "mmap" => 3,
        "mlock" => 4,
        "mmap+mlock" => 5,
        "dio" => 6,
        _ => 0
    };

    private static string? LoadModeValue(int index) => index switch
    {
        1 => "auto",
        2 => "none",
        3 => "mmap",
        4 => "mlock",
        5 => "mmap+mlock",
        6 => "dio",
        _ => null
    };

    private void BindDenseFlag(System.Windows.Controls.ComboBox combo, Action<bool?> apply)
    {
        combo.SelectionChanged += (_, _) =>
        {
            apply(FlagValue(combo.SelectedIndex));
            ConfigService.Save(_cfg);
            _router.WritePreset(_cfg);
        };
    }

    private void CommitNglOnBlur(TextBox box, Action<string?> apply)
    {
        var text = box.Text.Trim();
        string? value;
        if (string.IsNullOrWhiteSpace(text))
        {
            value = null;
        }
        else if (text.Equals("auto", StringComparison.OrdinalIgnoreCase) ||
                 text.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            value = text.ToLowerInvariant();
        }
        else if (!int.TryParse(text, out var layers) || layers < 0)
        {
            MessageBox.Show(this, "GPU 层数的合理取值：0≤整数，或 auto / all。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        else
        {
            value = layers.ToString();
        }

        apply(value);
        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    private void CommitHostOnBlur(TextBox box, Action<string> apply)
    {
        var text = box.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        else if (text.Any(char.IsControl) || text.Contains('[') || text.Contains(']') || text.Contains('='))
        {
            MessageBox.Show(this, "Host 不能包含换行、控制字符、方括号或等号。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        else
        {
            apply(text);
        }

        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    private string LastSaved(TextBox box) => _lastSaved.TryGetValue(box, out var v) ? v : "";

    /// <summary>全局数值失焦校验：空=不写；不合法弹窗并回滚。</summary>
    private void CommitNumberOnBlur(TextBox box, Action<int, bool> apply, string field,
        int min, int max, bool allowBlank = true)
    {
        var text = box.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            if (!allowBlank)
            {
                MessageBox.Show(this, $"{field} 的合理取值范围：{ConfigValidation.IntRange(min, max)}。",
                    "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
                box.Text = LastSaved(box);
                ApplyFocusLost();
                return;
            }
            apply(0, false);
        }
        else if (!int.TryParse(text, out var value) || value < min || value > max)
        {
            MessageBox.Show(this, $"{field} 的合理取值范围：{ConfigValidation.IntRange(min, max)}。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        else
        {
            apply(value, true);
        }

        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    /// <summary>可空整数：空=null；非法值弹窗并回滚。</summary>
    /// <summary>moe-cache-* 依赖 CPU MoE 层：未填层数时锁住缓存输入并显示提示。</summary>
    private void UpdateMoeCacheState()
    {
        var enabled = !string.IsNullOrWhiteSpace(MoeCpuLayersBox.Text);
        MoeCacheMibBox.IsEnabled = enabled;
        MoeCacheCpuShareBox.IsEnabled = enabled;
        MoeCacheHint.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CommitNullableIntOnBlur(TextBox box, Action<int?> apply, string field, int min, int max)
    {
        var text = box.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            apply(null);
        }
        else if (!int.TryParse(text, out var value) || value < min || value > max)
        {
            MessageBox.Show(this, $"{field} 的合理取值范围：{ConfigValidation.IntRange(min, max)}。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        else
        {
            apply(value);
        }

        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    private void CommitNullableDoubleOnBlur(TextBox box, Action<double?> apply, string field)
    {
        var text = box.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            apply(null);
        }
        else if (!double.TryParse(text, System.Globalization.NumberStyles.Float,
                     System.Globalization.CultureInfo.InvariantCulture, out var value) ||
                 value < 0 || value > 1)
        {
            MessageBox.Show(this, $"{field} 的合理取值范围：0≤取值≤1。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }
        else
        {
            apply(value);
        }

        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    /// <summary>全局 KV 精度失焦校验：空=不写；非法值弹窗并回滚。</summary>
    private void CommitCacheTypeOnBlur(TextBox box, Action<string, bool> apply, string field)
    {
        var text = box.Text.Trim();
        if (!ConfigValidation.IsCacheType(text))
        {
            MessageBox.Show(this,
                $"{field} 的合理取值范围：{ConfigValidation.CacheTypeRange}。",
                "参数设置", MessageBoxButton.OK, MessageBoxImage.Information);
            box.Text = LastSaved(box);
            ApplyFocusLost();
            return;
        }

        apply(text, text.Length > 0);
        ConfigService.Save(_cfg);
        ApplyFocusLost();
    }

    /// <summary>焦点离开后统一应用配置，使改动立即生效。</summary>
    private void ApplyFocusLost()
    {
        foreach (var box in new[]
        {
            LlamaPathBox, HostBox, PortBox, ApiKeyBox, CacheKBox, CacheVBox,
            BatchSizeBox, UBatchSizeBox, ThreadsBox, ThreadsBatchBox,
            CtxBox, NglBox, MaxModelsBox, MarginBox, MoeCpuLayersBox,
            MoeCacheMibBox, MoeCacheCpuShareBox
        })
        {
            _lastSaved[box] = box.Text;
        }

        // 配置改动立即生效：重写 preset
        _router.WritePreset(_cfg);
        // router 只在启动时读 preset：运行中的服务不会重读，
        // 已加载的模型实例仍用旧参数。必须明确告知，否则用户以为没生效。
        FooterStatus.Text = _router.Running
            ? "配置已保存。服务运行中——点「重启」应用新参数（重新加载模型也会应用）"
            : "配置已保存，下次启动服务时生效";
    }

    private void BindBlurCommit()
    {
        if (_blurBound) return;
        _blurBound = true;

        LlamaPathBox.LostKeyboardFocus += (s, _) => CommitOnBlur(LlamaPathBox, v => _cfg.LlamaServerPath = v);
        HostBox.LostKeyboardFocus += (s, _) => CommitHostOnBlur(HostBox, v => _cfg.Host = v);
        PortBox.LostKeyboardFocus += (s, _) => CommitNumberOnBlur(PortBox,
            (v, _) => _cfg.Port = v, "端口", 1, 65535, allowBlank: false);
        ApiKeyBox.LostKeyboardFocus += (s, _) => CommitOnBlur(ApiKeyBox, v => _cfg.ApiKey = v);
        CacheKBox.LostKeyboardFocus += (s, _) => CommitCacheTypeOnBlur(CacheKBox,
            (v, set) => { _cfg.KvCacheTypeK = v; _cfg.KvCacheTypeKSet = set; }, "KV Cache K 精度");
        CacheVBox.LostKeyboardFocus += (s, _) => CommitCacheTypeOnBlur(CacheVBox,
            (v, set) => { _cfg.KvCacheTypeV = v; _cfg.KvCacheTypeVSet = set; }, "KV Cache V 精度");
        BatchSizeBox.LostKeyboardFocus += (s, _) => CommitNumberOnBlur(BatchSizeBox,
            (v, set) => { _cfg.BatchSize = v; _cfg.BatchSizeSet = set; }, "batch-size", 1, int.MaxValue);
        UBatchSizeBox.LostKeyboardFocus += (s, _) => CommitNumberOnBlur(UBatchSizeBox,
            (v, set) => { _cfg.UBatchSize = v; _cfg.UBatchSizeSet = set; }, "ubatch",
            1, _cfg.BatchSizeSet ? _cfg.BatchSize : 2048);
        ThreadsBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(ThreadsBox,
            v => _cfg.Threads = v, "threads", 1, int.MaxValue);
        ThreadsBatchBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(ThreadsBatchBox,
            v => _cfg.ThreadsBatch = v, "threads-batch", 1, int.MaxValue);
        CtxBox.LostKeyboardFocus += (s, _) => CommitNumberOnBlur(CtxBox,
            (v, set) => { _cfg.ContextSize = v; _cfg.ContextSizeSet = set; }, "上下文长度", 1, int.MaxValue);
        NglBox.LostKeyboardFocus += (s, _) => CommitNglOnBlur(NglBox, value =>
        {
            _cfg.GpuLayersText = value;
            _cfg.GpuLayers = int.TryParse(value, out var layers) ? layers : 0;
            _cfg.GpuLayersSet = value is not null;
        });
        MaxModelsBox.LostKeyboardFocus += (s, _) => CommitNumberOnBlur(MaxModelsBox,
            (v, set) => { _cfg.MaxLoadedModels = v; _cfg.MaxLoadedModelsSet = set; }, "最多驻留模型数", 1, int.MaxValue);
        MarginBox.LostKeyboardFocus += (s, _) => CommitNumberOnBlur(MarginBox,
            (v, set) => { _cfg.MemoryMarginMiB = v; _cfg.MemoryMarginMiBSet = set; }, "显存余量", 0, int.MaxValue);
        MoeCpuLayersBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(MoeCpuLayersBox,
            v => _cfg.MoeCpuLayers = v, "MoE 专家留在内存", 0, int.MaxValue);
        MoeCpuLayersBox.TextChanged += (_, _) => UpdateMoeCacheState();
        MoeCacheMibBox.LostKeyboardFocus += (s, _) => CommitNullableIntOnBlur(MoeCacheMibBox,
            v => _cfg.MoeCacheMib = v, "MoE 缓存", 0, int.MaxValue);
        MoeCacheCpuShareBox.LostKeyboardFocus += (s, _) => CommitNullableDoubleOnBlur(MoeCacheCpuShareBox,
            v => _cfg.MoeCacheCpuShare = v, "缓存未命中 CPU 比例");
        // 初始化回滚基准
        foreach (var box in new[]
        {
            LlamaPathBox, HostBox, PortBox, ApiKeyBox, CacheKBox, CacheVBox,
            BatchSizeBox, UBatchSizeBox, ThreadsBox, ThreadsBatchBox,
            CtxBox, NglBox, MaxModelsBox, MarginBox, MoeCpuLayersBox,
            MoeCacheMibBox, MoeCacheCpuShareBox
        })
        {
            _lastSaved[box] = box.Text;
        }
    }

    /// <summary>沙盒 active 时锁住全局模型参数；服务器参数与窗口/托盘保持可用。</summary>
    private void UpdateSandboxLock()
    {
        var active = _cfg.Models.Any(m => m.IsProfileActive);
        if (SandboxLockHint is not null)
            SandboxLockHint.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

        System.Windows.Controls.Control[] globals =
        {
            CtxBox, CacheKBox, CacheVBox, NglBox, BatchSizeBox, UBatchSizeBox,
            ThreadsBox, ThreadsBatchBox, NoKvOffloadCombo, LoadModeCombo, SplitModeCombo,
            MainGpuBox, TensorSplitBox, NumaCombo, DeviceBox, NCpuFfnBox,
            RopeScalingCombo, RopeScaleBox, RopeFreqBaseBox, RopeFreqScaleBox,
            YarnOrigCtxBox, YarnExtFactorBox, YarnAttnFactorBox, YarnBetaSlowBox, YarnBetaFastBox,
            SeedBox, TopKBox, TopPBox, MinPBox, RepeatPenaltyBox, PresencePenaltyBox,
            FrequencyPenaltyBox, ReasoningCombo, ReasoningFormatCombo, ReasoningBudgetBox,
            MoeCpuLayersBox, MoeCacheMibBox, MoeCacheCpuShareBox
        };
        foreach (var control in globals)
        {
            control.IsEnabled = !active;
            control.Opacity = active ? 0.45 : 1.0;
        }

        // active 时只允许保存 deactive 配置；加载/恢复会替换全局配置，封锁。
        if (BtnLoadConfig is not null)
        {
            BtnLoadConfig.IsEnabled = !active;
            BtnLoadConfig.Opacity = active ? 0.45 : 1.0;
        }
        if (BtnResetSettings is not null)
        {
            BtnResetSettings.IsEnabled = !active;
            BtnResetSettings.Opacity = active ? 0.45 : 1.0;
        }
    }

    /// <summary>配置变更后统一保存、重写 preset 并刷新界面。</summary>
    private void ApplyConfigChange(string message)
    {
        ConfigService.Save(_cfg);
        _router.WritePreset(_cfg);
        RefreshModelList();
        FooterStatus.Text = message;
        _ = RefreshStatusAsync();
    }

    /// <summary>把一份配置的全部字段应用为当前配置。</summary>
    /// <remarks>
    /// 必须逐字段拷贝而不能替换 _cfg 引用：AgentService 等服务
    /// 持有 _cfg 的引用，替换引用会让它们继续读写旧配置。
    /// </remarks>
    private void ApplyLoadedConfig(AppConfig src)
    {
        _cfg.LlamaServerPath = src.LlamaServerPath;
        _cfg.Host = src.Host;
        _cfg.Port = src.Port;
        _cfg.ApiKey = src.ApiKey;
        _cfg.ContextSize = src.ContextSize;
        _cfg.ContextSizeSet = src.ContextSizeSet;
        _cfg.GpuLayers = src.GpuLayers;
        _cfg.GpuLayersSet = src.GpuLayersSet;
        _cfg.GpuLayersText = src.GpuLayersText;
        _cfg.Threads = src.Threads;
        _cfg.ThreadsBatch = src.ThreadsBatch;
        _cfg.NoKvOffload = src.NoKvOffload;
        _cfg.LoadMode = src.LoadMode;
        _cfg.SplitMode = src.SplitMode;
        _cfg.MainGpu = src.MainGpu;
        _cfg.TensorSplit = src.TensorSplit;
        _cfg.Numa = src.Numa;
        _cfg.Device = src.Device;
        _cfg.NCpuFfn = src.NCpuFfn;
        _cfg.RopeScaling = src.RopeScaling;
        _cfg.RopeScale = src.RopeScale;
        _cfg.RopeFreqBase = src.RopeFreqBase;
        _cfg.RopeFreqScale = src.RopeFreqScale;
        _cfg.YarnOrigCtx = src.YarnOrigCtx;
        _cfg.YarnExtFactor = src.YarnExtFactor;
        _cfg.YarnAttnFactor = src.YarnAttnFactor;
        _cfg.YarnBetaSlow = src.YarnBetaSlow;
        _cfg.YarnBetaFast = src.YarnBetaFast;
        _cfg.Seed = src.Seed;
        _cfg.TopK = src.TopK;
        _cfg.TopP = src.TopP;
        _cfg.MinP = src.MinP;
        _cfg.RepeatPenalty = src.RepeatPenalty;
        _cfg.PresencePenalty = src.PresencePenalty;
        _cfg.FrequencyPenalty = src.FrequencyPenalty;
        _cfg.Reasoning = src.Reasoning;
        _cfg.ReasoningFormat = src.ReasoningFormat;
        _cfg.ReasoningBudget = src.ReasoningBudget;
        _cfg.IsEmpty = src.IsEmpty;
        _cfg.KvCacheTypeK = src.KvCacheTypeK;
        _cfg.KvCacheTypeKSet = src.KvCacheTypeKSet;
        _cfg.KvCacheTypeV = src.KvCacheTypeV;
        _cfg.KvCacheTypeVSet = src.KvCacheTypeVSet;
        _cfg.BatchSize = src.BatchSize;
        _cfg.BatchSizeSet = src.BatchSizeSet;
        _cfg.UBatchSize = src.UBatchSize;
        _cfg.UBatchSizeSet = src.UBatchSizeSet;
        _cfg.MaxLoadedModels = src.MaxLoadedModels;
        _cfg.MaxLoadedModelsSet = src.MaxLoadedModelsSet;
        _cfg.MemoryMarginMiB = src.MemoryMarginMiB;
        _cfg.MemoryMarginMiBSet = src.MemoryMarginMiBSet;
        _cfg.MoeCpuLayers = src.MoeCpuLayers;
        _cfg.MoeCacheMib = src.MoeCacheMib;
        _cfg.MoeCacheCpuShare = src.MoeCacheCpuShare;
        _cfg.Models = src.Models;
        _cfg.SelectedModelId = src.SelectedModelId;
        _cfg.AutoStart = src.AutoStart;
        _cfg.CloseAction = src.CloseAction;
        _cfg.ClosePromptDisabled = src.ClosePromptDisabled;
        _cfg.Agent = src.Agent;
    }

    /// <summary>配置整体替换后统一落盘、重写 preset 并刷新全部界面。</summary>
    private void RefreshAfterConfigReplaced(string message)
    {
        ConfigService.Save(_cfg);
        _router.WritePreset(_cfg);

        LoadSettingsIntoUi();
        BindBlurCommit();
        RefreshModelList();
        RefreshConfigPath();

        FooterStatus.Text = _router.Running
            ? message + "。服务运行中——点「重启」应用新参数"
            : message;
    }

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        // 恢复默认 = 加载默认配置文件（config\default.json）。
        // 实时配置 dashboard.json 与默认配置严格分离；default.json 不存在时恢复空配置。
        // 空模型清单是合法配置，不再触发出厂重建。
        var fresh = ConfigService.LoadDefault();
        var fromEmpty = false;

        if (fresh is null)
        {
            // 未找到 default.json：直接生成空配置；不要先删除 dashboard.json，
            // 避免删除后崩溃导致用户配置消失。
            fresh = new AppConfig { IsEmpty = true };
            fromEmpty = true;
        }

        ApplyLoadedConfig(fresh);
        var emptyResult = _cfg.IsEmpty;

        RefreshAfterConfigReplaced(fromEmpty
            ? "已恢复空配置（未找到 default.json；已重建空 dashboard.json）"
            : $"已恢复默认配置（来自 config\\default.json：{_cfg.Models.Count} 个模型）");

        if (emptyResult)
        {
            // 上一步的 Save 会把状态标为已编辑；空配置仍应保持空参数界面。
            _cfg.IsEmpty = true;
            LoadSettingsIntoUi();
        }
    }

    /// <summary>
    /// 保存配置：弹出系统的保存文件对话框（SaveFileDialog，俗称"另存为"），
    /// 默认目录为程序目录下的 config\，默认文件名 default.json。
    /// 直接保存为 config\default.json 即替换默认配置（恢复默认加载的就是它）。
    /// </summary>
    private void SaveConfig_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ConfigService.ConfigDirectory);

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存配置",
            InitialDirectory = ConfigService.ConfigDirectory,
            FileName = "default.json",
            DefaultExt = ".json",
            Filter = "JSON 配置|*.json|所有文件|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            AtomicFile.WriteAllText(dlg.FileName, ConfigService.Serialize(_cfg));
            FooterStatus.Text = Path.GetFullPath(dlg.FileName).Equals(
                    Path.GetFullPath(ConfigService.DefaultConfigPath), StringComparison.OrdinalIgnoreCase)
                ? "已保存为默认配置（config\\default.json），「恢复默认」将加载它"
                : "配置已保存到 " + dlg.FileName;
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "保存失败：" + ex.Message;
        }
    }

    /// <summary>
    /// 加载配置：弹出系统的打开文件对话框（OpenFileDialog），
    /// 默认目录为程序目录下的 config\。加载后立即应用为当前实时配置并落盘。
    /// </summary>
    private void LoadConfig_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ConfigService.ConfigDirectory);

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "加载配置",
            InitialDirectory = ConfigService.ConfigDirectory,
            Filter = "JSON 配置|*.json|所有文件|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var loaded = ConfigService.Deserialize(File.ReadAllText(dlg.FileName));
            if (loaded is null)
            {
                FooterStatus.Text = "加载失败：文件不是有效的配置 JSON，或 schemaVersion 不受支持";
                return;
            }
            if (AliasValidation.Validate(loaded) is { } aliasProblem)
            {
                FooterStatus.Text = "加载失败：alias 配置冲突：" + aliasProblem;
                return;
            }

            ApplyLoadedConfig(loaded);
            RefreshAfterConfigReplaced($"已加载 {Path.GetFileName(dlg.FileName)}（{_cfg.Models.Count} 个模型）");
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "加载失败：" + ex.Message;
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting) return;

        // 第一次关闭时询问用户：隐藏到后台 / 退出程序，可勾选「不再提示」
        if (!_cfg.ClosePromptDisabled)
        {
            var dialog = new CloseConfirmWindow(_cfg.CloseAction, _cfg.ClosePromptDisabled);
            try
            {
                // 主窗口处于隐藏状态时不能作为 Owner
                if (IsVisible) dialog.Owner = this;
            }
            catch { }

            var confirmed = dialog.ShowDialog() == true && dialog.Confirmed;

            if (!confirmed)
            {
                e.Cancel = true;
                return;
            }

            _cfg.CloseAction = dialog.SelectedAction;
            _cfg.ClosePromptDisabled = dialog.NeverAsk;
            ConfigService.Save(_cfg);

            // 弹窗里勾选/取消「不再提示」后，同步设置页的显示，
            // 否则设置页仍显示勾选前的旧状态。
            LoadSettingsIntoUi();
        }

        if (_cfg.CloseAction == CloseAction.MinimizeToTray)
        {
            e.Cancel = true;
            WindowStateStore.Capture(this);
            WindowAnimator.Minimize(this);
            _tray.ShowBalloon("llama-manager", "已隐藏到后台，右键托盘图标可打开或退出。");
            return;
        }

        // 选择退出：走完整的退出流程
        _exiting = true;
        _timer.Stop();
        _tray.Dispose();
        _router.Dispose();
        _monitor.Dispose();
        try { _themeMenu?.Close(); } catch { }
    }
}
