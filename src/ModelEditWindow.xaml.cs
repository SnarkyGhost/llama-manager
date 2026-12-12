using System.IO;
using System.Windows;
using System.Windows.Controls;
using LlamaManager.Services;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;

namespace LlamaManager;

public partial class ModelEditWindow : Window
{
    private readonly ModelProfile _profile;
    private readonly bool _isNew;
    private readonly AppConfig _cfg;
    private readonly Dictionary<string, string>? _sandboxParameters;
    private MtpMode _lastAcceptedMode = MtpMode.None;
    private bool _syncingSpec;

    public Dictionary<string, string>? SandboxParametersAfterEdit { get; private set; }

    public ModelEditWindow(ModelProfile profile, bool isNew, AppConfig? cfg = null,
        Dictionary<string, string>? sandboxParameters = null)
    {
        InitializeComponent();
        _sandboxParameters = sandboxParameters;

        TooltipBinder.Apply(this,
            ("NameBox", "ui:model-name", null),
            ("ModelPathBox", "ui:model-path", null),
            ("AliasBox", "ui:alias", null),
            ("CtxBox", "preset:ctx-size", "留空继承全局；全局 0 = 模型自带上下文。"),
            ("NglBox", "preset:n-gpu-layers", "留空继承全局；0 = 纯 CPU；正整数 = 卸载层数；可填 auto / all。"),
            ("CacheKBox", "preset:cache-type-k", "留空继承全局；允许值与全局 KV 精度相同。"),
            ("CacheVBox", "preset:cache-type-v", "留空继承全局；允许值与全局 KV 精度相同。"),
            ("SlotsBox", "preset:parallel", "留空 = auto；0 = 强制 auto；正整数 = 固定槽位数。"),
            ("BatchSizeBox", "preset:batch-size", "留空继承全局；逻辑批大小。"),
            ("UBatchSizeBox", "preset:ubatch-size", "留空继承全局；物理微批大小，必须 ≤ batch-size。"),
            ("DraftPathBox", "preset:model-draft", null),
            ("MtpSpecCombo", "ui:spec-type-combo", null),
            ("DraftMoeCpuLayersBox", "preset:spec-draft-cpu-moe",
                "空=不设置；0=全部草稿 MoE 专家留在内存；N=前 N 层。"));

        _profile = profile;
        _isNew = isNew;
        _cfg = cfg ?? new AppConfig();

        Title = isNew ? "添加模型" : "编辑模型";

        // ---- 基础参数 ----
        NameBox.Text = profile.Name;
        ModelPathBox.Text = profile.ModelPath;
        UpdateMoeHint();
        AliasBox.Text = profile.Alias;
        CtxBox.Text = profile.ContextSizeOverrideSet ? profile.ContextSizeOverride.ToString() : "";
        NglBox.Text = profile.GpuLayersOverrideText ??
                      (profile.GpuLayersOverrideSet ? profile.GpuLayersOverride.ToString() : "");
        ThreadsBox.Text = profile.ThreadsOverride?.ToString() ?? "";
        ThreadsBatchBox.Text = profile.ThreadsBatchOverride?.ToString() ?? "";
        NoKvOffloadCombo.SelectedIndex = FlagIndex(profile.NoKvOffloadOverride);
        LoadModeCombo.SelectedIndex = LoadModeIndex(profile.LoadModeOverride);
        SplitModeCombo.SelectedIndex = SplitModeIndex(profile.SplitModeOverride);
        MainGpuBox.Text = profile.MainGpuOverride?.ToString() ?? "";
        TensorSplitBox.Text = profile.TensorSplitOverride ?? "";
        NumaCombo.SelectedIndex = NumaIndex(profile.NumaOverride);
        DeviceBox.Text = profile.DeviceOverride ?? "";
        NCpuFfnBox.Text = profile.NCpuFfnOverride?.ToString() ?? "";
        MoeCpuLayersBox.Text = profile.MoeCpuLayersOverride?.ToString() ?? "";
        MoeCacheMibBox.Text = profile.MoeCacheMibOverride?.ToString() ?? "";
        MoeCacheCpuShareBox.Text = profile.MoeCacheCpuShareOverride?.ToString("0.###") ?? "";
        RopeScalingCombo.SelectedIndex = RopeScalingIndex(profile.RopeScalingOverride);
        RopeScaleBox.Text = profile.RopeScaleOverride?.ToString("0.###") ?? "";
        RopeFreqBaseBox.Text = profile.RopeFreqBaseOverride?.ToString("0.###") ?? "";
        RopeFreqScaleBox.Text = profile.RopeFreqScaleOverride?.ToString("0.###") ?? "";
        YarnOrigCtxBox.Text = profile.YarnOrigCtxOverride?.ToString() ?? "";
        YarnExtFactorBox.Text = profile.YarnExtFactorOverride?.ToString("0.###") ?? "";
        YarnAttnFactorBox.Text = profile.YarnAttnFactorOverride?.ToString("0.###") ?? "";
        YarnBetaSlowBox.Text = profile.YarnBetaSlowOverride?.ToString("0.###") ?? "";
        YarnBetaFastBox.Text = profile.YarnBetaFastOverride?.ToString("0.###") ?? "";
        SeedBox.Text = profile.SeedOverride?.ToString() ?? "";
        TopKBox.Text = profile.TopKOverride?.ToString() ?? "";
        TopPBox.Text = profile.TopPOverride?.ToString("0.###") ?? "";
        MinPBox.Text = profile.MinPOverride?.ToString("0.###") ?? "";
        RepeatPenaltyBox.Text = profile.RepeatPenaltyOverride?.ToString("0.###") ?? "";
        PresencePenaltyBox.Text = profile.PresencePenaltyOverride?.ToString("0.###") ?? "";
        FrequencyPenaltyBox.Text = profile.FrequencyPenaltyOverride?.ToString("0.###") ?? "";
        ChatTemplateFileBox.Text = profile.ChatTemplateFile ?? "";
        ReasoningCombo.SelectedIndex = ReasoningIndex(profile.ReasoningOverride);
        ReasoningFormatCombo.SelectedIndex = ReasoningFormatIndex(profile.ReasoningFormatOverride);
        ReasoningBudgetBox.Text = profile.ReasoningBudgetOverride?.ToString() ?? "";
        RawPresetBox.Text = profile.RawPreset ?? "";
        CacheKBox.Text = profile.CacheTypeKOverride ?? "";
        CacheVBox.Text = profile.CacheTypeVOverride ?? "";
        SlotsBox.Text = profile.ParallelOverride?.ToString() ?? "";
        SlotsBox.TextChanged += (_, _) => UpdateKvUnifiedVisibility();
        KvUnifiedCombo.SelectionChanged += (_, _) => UpdateContextWarning();
        CtxBox.TextChanged += (_, _) => UpdateContextWarning();
        var kvInitial = ResolveKvUnified(profile.ParallelOverride);
        KvUnifiedCombo.SelectedIndex = kvInitial.Value == "on" ? 1 : 0;
        UpdateKvUnifiedVisibility();
        BatchSizeBox.Text = profile.BatchSizeOverrideSet ? profile.BatchSizeOverride.ToString() : "";
        UBatchSizeBox.Text = profile.UBatchSizeOverrideSet ? profile.UBatchSizeOverride.ToString() : "";
        EnabledCheck.IsChecked = profile.Enabled;
        DisabledCheck.IsChecked = !profile.Enabled;

        // ---- 投机解码参数 ----
        _syncingSpec = true;
        _lastAcceptedMode = profile.MtpMode;
        MtpSpecCombo.SelectedIndex = ModeToIndex(profile.MtpMode);
        DraftPathBox.Text = profile.DraftModelPath ?? "";
        DraftKBox.Text = profile.DraftCacheTypeK ?? "";
        DraftVBox.Text = profile.DraftCacheTypeV ?? "";
        DraftNBox.Text = profile.DraftNMaxOverrideSet ? profile.DraftNMaxOverride.ToString() : "";
        DraftNglBox.Text = profile.DraftNglOverride ?? "";
        DraftMoeCpuLayersBox.Text = profile.DraftMoeCpuLayers?.ToString() ?? "";
        SpecNUbatchBox.Text = profile.SpecDraftNUbatchSet ? profile.SpecDraftNUbatch.ToString() : "";
        DraftNMinBox.Text = profile.DraftNMin is >= 0 ? profile.DraftNMin.ToString() : "";
        DraftPMinBox.Text = profile.DraftPMin is >= 0 ? profile.DraftPMin.Value.ToString("0.###") : "";
        DraftPSplitBox.Text = profile.DraftPSplit is >= 0 ? profile.DraftPSplit.Value.ToString("0.###") : "";
        DraftThreadsBox.Text = profile.DraftThreads is > 0 ? profile.DraftThreads.ToString() : "";
        DraftThreadsBatchBox.Text = profile.DraftThreadsBatch is > 0 ? profile.DraftThreadsBatch.ToString() : "";
        DraftDeviceBox.Text = profile.DraftDevice ?? "";
        BackendSamplingCombo.SelectedIndex = profile.DraftBackendSampling switch
        {
            true => 1,
            false => 2,
            _ => 0
        };
        DraftSamplingCombo.SelectedIndex = profile.DraftSampling switch
        {
            "greedy" => 1,
            "probabilistic" => 2,
            _ => 0
        };

        NgramSimpleCheck.IsChecked = profile.NgramTypes.Contains("ngram-simple");
        NgramMapKCheck.IsChecked = profile.NgramTypes.Contains("ngram-map-k");
        NgramMapK4vCheck.IsChecked = profile.NgramTypes.Contains("ngram-map-k4v");
        NgramModCheck.IsChecked = profile.NgramTypes.Contains("ngram-mod");
        NgramCacheCheck.IsChecked = profile.NgramTypes.Contains("ngram-cache");
        NgramSimpleNBox.Text = profile.NgramSimpleSizeN?.ToString() ?? "";
        NgramSimpleMBox.Text = profile.NgramSimpleSizeM?.ToString() ?? "";
        NgramSimpleHitsBox.Text = profile.NgramSimpleMinHits?.ToString() ?? "";
        NgramMapKNBox.Text = profile.NgramMapKSizeN?.ToString() ?? "";
        NgramMapKMBox.Text = profile.NgramMapKSizeM?.ToString() ?? "";
        NgramMapKHitsBox.Text = profile.NgramMapKMinHits?.ToString() ?? "";
        NgramMapK4vNBox.Text = profile.NgramMapK4vSizeN?.ToString() ?? "";
        NgramMapK4vMBox.Text = profile.NgramMapK4vSizeM?.ToString() ?? "";
        NgramMapK4vHitsBox.Text = profile.NgramMapK4vMinHits?.ToString() ?? "";
        NgramModMatchBox.Text = profile.NgramModNMatch?.ToString() ?? "";
        NgramModMinBox.Text = profile.NgramModNMin?.ToString() ?? "";
        NgramModMaxBox.Text = profile.NgramModNMax?.ToString() ?? "";
        ExtraShardList.Children.Clear();
        foreach (var shard in profile.ExtraShards)
            AddExtraShardRow(shard);
        _syncingSpec = false;

        // 路径不存在时只清空本页用于重新填写，不改已保存配置。
        if (!isNew && !string.IsNullOrWhiteSpace(profile.ModelPath) && !File.Exists(profile.ModelPath))
        {
            var oldPath = profile.ModelPath;
            ClearPageForMissingPath();
            PathWarning.Visibility = Visibility.Visible;
            PathWarning.Text = $"原模型路径不存在：{oldPath}\n本页已清空，请重新选择 GGUF 文件；保存前必须指定存在的路径。";
        }

        EnabledCheck.Checked += (_, _) => UpdateEnabledGate();
        DisabledCheck.Checked += (_, _) => UpdateEnabledGate();
        MtpSpecCombo.SelectionChanged += MtpSpecCombo_SelectionChanged;
        DraftPathBox.TextChanged += (_, _) => UpdateSpecGate();
        ModelPathBox.TextChanged += (_, _) => UpdateSpecGate();
        UpdateEnabledGate();
        UpdateDefaultLabels();
        UpdateSpecLabels();
        ShowActiveProfile();
    }

    private void ShowActiveProfile()
    {
        var active = _sandboxParameters ?? _profile.ActiveParameters;
        if (active is null && !_profile.IsProfileActive) return;
        active ??= new Dictionary<string, string>();

        ActiveProfilePanel.Visibility = Visibility.Visible;
        ActiveProfileTitle.Text =
            $"沙盒 active：{_profile.ActiveProfileName ?? "profile"}（保存写回覆盖层，不写 dashboard）";
        ActiveProfileParamsBox.Text = string.Join(Environment.NewLine,
            active.Select(kv => $"{kv.Key} = {kv.Value}"));
        ApplySandboxToUi(active);
    }

    private static readonly HashSet<string> ActiveKnownPresetKeys =
        ParameterCatalog.All.Where(x => !string.IsNullOrWhiteSpace(x.PresetKey))
            .Select(x => x.PresetKey!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static MtpMode ActiveModeFromSpecType(IReadOnlyDictionary<string, string> p, string spec)
    {
        var types = spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var draft = types.FirstOrDefault(x => x.StartsWith("draft-", StringComparison.OrdinalIgnoreCase));
        return draft?.ToLowerInvariant() switch
        {
            "draft-mtp" => p.ContainsKey("model-draft") ? MtpMode.External : MtpMode.Embedded,
            "draft-simple" => MtpMode.Simple,
            "draft-eagle3" => MtpMode.Eagle3,
            "draft-dflash" => MtpMode.DFlash,
            "draft-dflash2" => MtpMode.DFlash2,
            "draft-dspark" => MtpMode.DSpark,
            "draft-lilicorr" => MtpMode.LiliCorr,
            _ => MtpMode.None
        };
    }

    private static string ActiveDraftSpecType(MtpMode mode) => mode switch
    {
        MtpMode.Embedded or MtpMode.External => "draft-mtp",
        MtpMode.Simple => "draft-simple",
        MtpMode.Eagle3 => "draft-eagle3",
        MtpMode.DFlash => "draft-dflash",
        MtpMode.DFlash2 => "draft-dflash2",
        MtpMode.DSpark => "draft-dspark",
        MtpMode.LiliCorr => "draft-lilicorr",
        _ => ""
    };

    private static int DraftSamplingIndex(string? value) => value?.ToLowerInvariant() switch
    {
        "greedy" => 1,
        "probabilistic" => 2,
        _ => 0
    };

    private static string DraftSamplingValue(int index) => index switch
    {
        1 => "greedy",
        2 => "probabilistic",
        _ => ""
    };

    private static int BackendSamplingIndex(string? value) => value switch
    {
        "1" or "on" => 1,
        "0" or "off" => 2,
        _ => 0
    };

    private static string BackendSamplingValue(int index) => index switch
    {
        1 => "1",
        2 => "0",
        _ => ""
    };

    private void ClearActiveParameterFields()
    {
        _syncingSpec = true;
        MtpSpecCombo.SelectedIndex = 0;
        DraftSamplingCombo.SelectedIndex = 0;
        BackendSamplingCombo.SelectedIndex = 0;
        NgramSimpleCheck.IsChecked = false;
        NgramMapKCheck.IsChecked = false;
        NgramMapK4vCheck.IsChecked = false;
        NgramModCheck.IsChecked = false;
        NgramCacheCheck.IsChecked = false;
        _syncingSpec = false;

        foreach (var box in new[]
        {
            CtxBox, NglBox, CacheKBox, CacheVBox, MoeCpuLayersBox, MoeCacheMibBox,
            MoeCacheCpuShareBox, ThreadsBox, ThreadsBatchBox, BatchSizeBox, UBatchSizeBox,
            SlotsBox, MainGpuBox, TensorSplitBox, DeviceBox, NCpuFfnBox, RopeScaleBox,
            RopeFreqBaseBox, RopeFreqScaleBox, YarnOrigCtxBox, YarnExtFactorBox,
            YarnAttnFactorBox, YarnBetaSlowBox, YarnBetaFastBox, SeedBox, TopKBox,
            TopPBox, MinPBox, RepeatPenaltyBox, PresencePenaltyBox, FrequencyPenaltyBox,
            ReasoningBudgetBox, ChatTemplateFileBox, DraftPathBox, DraftNBox, DraftNMinBox,
            DraftPSplitBox, DraftPMinBox, DraftThreadsBox, DraftThreadsBatchBox,
            DraftDeviceBox, DraftKBox, DraftVBox, DraftNglBox, SpecNUbatchBox,
            DraftMoeCpuLayersBox, NgramSimpleNBox, NgramSimpleMBox, NgramSimpleHitsBox,
            NgramMapKNBox, NgramMapKMBox, NgramMapKHitsBox, NgramMapK4vNBox,
            NgramMapK4vMBox, NgramMapK4vHitsBox, NgramModMatchBox, NgramModMinBox,
            NgramModMaxBox, RawPresetBox
        }) box.Text = "";

        foreach (var combo in new[]
        {
            LoadModeCombo, SplitModeCombo, NumaCombo, RopeScalingCombo, ReasoningCombo,
            ReasoningFormatCombo, NoKvOffloadCombo, KvUnifiedCombo
        }) combo.SelectedIndex = 0;

        UpdateSpecGate();
        UpdateSpecLabels();
    }

    private void ApplySandboxToUi(Dictionary<string, string> p)
    {
        ClearActiveParameterFields();

        void SetText(string key, TextBox box)
        {
            if (p.TryGetValue(key, out var value)) box.Text = value;
        }
        void SetCombo(string key, ComboBox combo, Func<string, int> index)
        {
            if (!p.TryGetValue(key, out var value)) return;
            combo.SelectedIndex = Math.Max(0, index(value));
        }

        if (p.TryGetValue("spec-type", out var specType))
        {
            _syncingSpec = true;
            var mode = ActiveModeFromSpecType(p, specType);
            MtpSpecCombo.SelectedIndex = ModeToIndex(mode);
            _lastAcceptedMode = mode;
            _syncingSpec = false;

            var parts = specType.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            NgramSimpleCheck.IsChecked = parts.Contains("ngram-simple", StringComparer.OrdinalIgnoreCase);
            NgramMapKCheck.IsChecked = parts.Contains("ngram-map-k", StringComparer.OrdinalIgnoreCase);
            NgramMapK4vCheck.IsChecked = parts.Contains("ngram-map-k4v", StringComparer.OrdinalIgnoreCase);
            NgramModCheck.IsChecked = parts.Contains("ngram-mod", StringComparer.OrdinalIgnoreCase);
            NgramCacheCheck.IsChecked = parts.Contains("ngram-cache", StringComparer.OrdinalIgnoreCase);
        }
        SetText("chat-template-file", ChatTemplateFileBox);

        SetText("ctx-size", CtxBox);
        SetText("n-gpu-layers", NglBox);
        SetText("cache-type-k", CacheKBox);
        SetText("cache-type-v", CacheVBox);
        if (p.TryGetValue("cpu-moe", out var cpuMoe) && cpuMoe == "1")
            MoeCpuLayersBox.Text = "0";
        else
            SetText("n-cpu-moe", MoeCpuLayersBox);
        SetText("moe-cache-mib", MoeCacheMibBox);
        SetText("moe-cache-cpu-share", MoeCacheCpuShareBox);
        SetText("threads", ThreadsBox);
        SetText("threads-batch", ThreadsBatchBox);
        SetText("batch-size", BatchSizeBox);
        SetText("ubatch-size", UBatchSizeBox);
        SetText("parallel", SlotsBox);
        SetText("main-gpu", MainGpuBox);
        SetText("tensor-split", TensorSplitBox);
        SetText("device", DeviceBox);
        SetText("n-cpu-ffn", NCpuFfnBox);
        SetText("rope-scale", RopeScaleBox);
        SetText("rope-freq-base", RopeFreqBaseBox);
        SetText("rope-freq-scale", RopeFreqScaleBox);
        SetText("yarn-orig-ctx", YarnOrigCtxBox);
        SetText("yarn-ext-factor", YarnExtFactorBox);
        SetText("yarn-attn-factor", YarnAttnFactorBox);
        SetText("yarn-beta-slow", YarnBetaSlowBox);
        SetText("yarn-beta-fast", YarnBetaFastBox);
        SetText("seed", SeedBox);
        SetText("top-k", TopKBox);
        SetText("top-p", TopPBox);
        SetText("min-p", MinPBox);
        SetText("repeat-penalty", RepeatPenaltyBox);
        SetText("presence-penalty", PresencePenaltyBox);
        SetText("frequency-penalty", FrequencyPenaltyBox);
        SetText("reasoning-budget", ReasoningBudgetBox);
        SetText("model-draft", DraftPathBox);
        SetText("spec-draft-n-max", DraftNBox);
        SetText("spec-draft-n-min", DraftNMinBox);
        SetText("spec-draft-p-split", DraftPSplitBox);
        SetText("spec-draft-p-min", DraftPMinBox);
        SetText("spec-draft-threads", DraftThreadsBox);
        SetText("spec-draft-threads-batch", DraftThreadsBatchBox);
        SetText("spec-draft-device", DraftDeviceBox);
        SetText("cache-type-k-draft", DraftKBox);
        SetText("cache-type-v-draft", DraftVBox);
        SetText("spec-draft-ngl", DraftNglBox);
        SetText("spec-draft-n-ubatch", SpecNUbatchBox);
        if (p.TryGetValue("spec-draft-cpu-moe", out var draftCpuMoe) && draftCpuMoe == "1")
            DraftMoeCpuLayersBox.Text = "0";
        else
            SetText("spec-draft-n-cpu-moe", DraftMoeCpuLayersBox);

        SetCombo("load-mode", LoadModeCombo, LoadModeIndex);
        SetCombo("split-mode", SplitModeCombo, SplitModeIndex);
        SetCombo("numa", NumaCombo, NumaIndex);
        SetCombo("rope-scaling", RopeScalingCombo, RopeScalingIndex);
        SetCombo("reasoning", ReasoningCombo, ReasoningIndex);
        SetCombo("reasoning-format", ReasoningFormatCombo, ReasoningFormatIndex);
        if (p.TryGetValue("no-kv-offload", out var noKv))
            NoKvOffloadCombo.SelectedIndex = noKv == "1" ? 1 : noKv == "0" ? 2 : 0;
        if (p.TryGetValue("kv-unified", out var kv))
            KvUnifiedCombo.SelectedIndex = kv is "1" or "on" ? 1 : 0;

        SetText("spec-ngram-simple-size-n", NgramSimpleNBox);
        SetText("spec-ngram-simple-size-m", NgramSimpleMBox);
        SetText("spec-ngram-simple-min-hits", NgramSimpleHitsBox);
        SetText("spec-ngram-map-k-size-n", NgramMapKNBox);
        SetText("spec-ngram-map-k-size-m", NgramMapKMBox);
        SetText("spec-ngram-map-k-min-hits", NgramMapKHitsBox);
        SetText("spec-ngram-map-k4v-size-n", NgramMapK4vNBox);
        SetText("spec-ngram-map-k4v-size-m", NgramMapK4vMBox);
        SetText("spec-ngram-map-k4v-min-hits", NgramMapK4vHitsBox);
        SetText("spec-ngram-mod-n-match", NgramModMatchBox);
        SetText("spec-ngram-mod-n-min", NgramModMinBox);
        SetText("spec-ngram-mod-n-max", NgramModMaxBox);
        if (p.TryGetValue("spec-draft-sampling", out var draftSampling))
            DraftSamplingCombo.SelectedIndex = DraftSamplingIndex(draftSampling);
        if (p.TryGetValue("spec-draft-backend-sampling", out var backendSampling))
            BackendSamplingCombo.SelectedIndex = BackendSamplingIndex(backendSampling);

        RawPresetBox.Text = string.Join(Environment.NewLine,
            p.Where(kv => !ActiveKnownPresetKeys.Contains(kv.Key))
             .Select(kv => $"{kv.Key} = {kv.Value}"));
        UpdateSpecGate();
        UpdateSpecLabels();
    }

    private Dictionary<string, string> CaptureSandboxFromUi()
    {
        var p = new Dictionary<string, string>(
            _sandboxParameters ?? _profile.ActiveParameters ?? new Dictionary<string, string>(),
            StringComparer.Ordinal);

        void Put(string key, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) p.Remove(key);
            else p[key] = value.Trim();
        }

        // flash-attn 是应用时派生参数，不进入 active 快照。
        p.Remove("flash-attn");

        Put("ctx-size", CtxBox.Text);
        Put("n-gpu-layers", NglBox.Text);
        Put("cache-type-k", CacheKBox.Text);
        Put("cache-type-v", CacheVBox.Text);
        Put("threads", ThreadsBox.Text);
        Put("threads-batch", ThreadsBatchBox.Text);
        Put("batch-size", BatchSizeBox.Text);
        Put("ubatch-size", UBatchSizeBox.Text);
        Put("parallel", SlotsBox.Text);
        Put("main-gpu", MainGpuBox.Text);
        Put("tensor-split", TensorSplitBox.Text);
        Put("device", DeviceBox.Text);
        Put("n-cpu-ffn", NCpuFfnBox.Text);
        if (string.IsNullOrWhiteSpace(MoeCpuLayersBox.Text))
        {
            p.Remove("cpu-moe");
            p.Remove("n-cpu-moe");
        }
        else if (MoeCpuLayersBox.Text.Trim() == "0")
        {
            p["cpu-moe"] = "1";
            p.Remove("n-cpu-moe");
        }
        else
        {
            p["n-cpu-moe"] = MoeCpuLayersBox.Text.Trim();
            p.Remove("cpu-moe");
        }
        Put("moe-cache-mib", MoeCacheMibBox.Text);
        Put("moe-cache-cpu-share", MoeCacheCpuShareBox.Text);
        Put("rope-scale", RopeScaleBox.Text);
        Put("rope-freq-base", RopeFreqBaseBox.Text);
        Put("rope-freq-scale", RopeFreqScaleBox.Text);
        Put("yarn-orig-ctx", YarnOrigCtxBox.Text);
        Put("yarn-ext-factor", YarnExtFactorBox.Text);
        Put("yarn-attn-factor", YarnAttnFactorBox.Text);
        Put("yarn-beta-slow", YarnBetaSlowBox.Text);
        Put("yarn-beta-fast", YarnBetaFastBox.Text);
        Put("seed", SeedBox.Text);
        Put("top-k", TopKBox.Text);
        Put("top-p", TopPBox.Text);
        Put("min-p", MinPBox.Text);
        Put("repeat-penalty", RepeatPenaltyBox.Text);
        Put("presence-penalty", PresencePenaltyBox.Text);
        Put("frequency-penalty", FrequencyPenaltyBox.Text);
        Put("reasoning-budget", ReasoningBudgetBox.Text);
        Put("chat-template-file", ChatTemplateFileBox.Text);
        var activeMode = IndexToMode(MtpSpecCombo.SelectedIndex);

        // 草稿参数整体重建：切到“不启用”时不能保留旧 draft 键。
        foreach (var key in p.Keys.Where(k =>
                     k.Equals("model-draft", StringComparison.OrdinalIgnoreCase) ||
                     k.Equals("cache-type-k-draft", StringComparison.OrdinalIgnoreCase) ||
                     k.Equals("cache-type-v-draft", StringComparison.OrdinalIgnoreCase) ||
                     k.StartsWith("spec-draft-", StringComparison.OrdinalIgnoreCase)).ToList())
            p.Remove(key);

        if (activeMode != MtpMode.None)
        {
            if (NeedsDraftPath(activeMode))
                Put("model-draft", DraftPathBox.Text);
            Put("spec-draft-n-max", DraftNBox.Text);
            Put("spec-draft-n-min", DraftNMinBox.Text);
            Put("spec-draft-p-split", DraftPSplitBox.Text);
            Put("spec-draft-p-min", DraftPMinBox.Text);
            Put("spec-draft-threads", DraftThreadsBox.Text);
            Put("spec-draft-threads-batch", DraftThreadsBatchBox.Text);
            Put("spec-draft-device", DraftDeviceBox.Text);
            Put("cache-type-k-draft", DraftKBox.Text);
            Put("cache-type-v-draft", DraftVBox.Text);
            Put("spec-draft-ngl", DraftNglBox.Text);
            Put("spec-draft-n-ubatch", SpecNUbatchBox.Text);
            Put("spec-draft-sampling", DraftSamplingValue(DraftSamplingCombo.SelectedIndex));
            Put("spec-draft-backend-sampling", BackendSamplingValue(BackendSamplingCombo.SelectedIndex));

            var draftMoeLayers = DraftMoeCpuLayersBox.Text.Trim();
            if (draftMoeLayers == "0")
            {
                p["spec-draft-cpu-moe"] = "1";
                p.Remove("spec-draft-n-cpu-moe");
            }
            else if (int.TryParse(draftMoeLayers, out var draftMoeN) && draftMoeN > 0)
            {
                p["spec-draft-n-cpu-moe"] = draftMoeN.ToString();
                p.Remove("spec-draft-cpu-moe");
            }
            else
            {
                p.Remove("spec-draft-cpu-moe");
                p.Remove("spec-draft-n-cpu-moe");
            }
        }

        Put("spec-ngram-simple-size-n", NgramSimpleNBox.Text);
        Put("spec-ngram-simple-size-m", NgramSimpleMBox.Text);
        Put("spec-ngram-simple-min-hits", NgramSimpleHitsBox.Text);
        Put("spec-ngram-map-k-size-n", NgramMapKNBox.Text);
        Put("spec-ngram-map-k-size-m", NgramMapKMBox.Text);
        Put("spec-ngram-map-k-min-hits", NgramMapKHitsBox.Text);
        Put("spec-ngram-map-k4v-size-n", NgramMapK4vNBox.Text);
        Put("spec-ngram-map-k4v-size-m", NgramMapK4vMBox.Text);
        Put("spec-ngram-map-k4v-min-hits", NgramMapK4vHitsBox.Text);
        Put("spec-ngram-mod-n-match", NgramModMatchBox.Text);
        Put("spec-ngram-mod-n-min", NgramModMinBox.Text);
        Put("spec-ngram-mod-n-max", NgramModMaxBox.Text);

        var activeSpec = new List<string>();
        var activeDraftType = ActiveDraftSpecType(activeMode);
        if (activeDraftType.Length > 0) activeSpec.Add(activeDraftType);
        if (NgramSimpleCheck.IsChecked == true) activeSpec.Add("ngram-simple");
        if (NgramMapKCheck.IsChecked == true) activeSpec.Add("ngram-map-k");
        if (NgramMapK4vCheck.IsChecked == true) activeSpec.Add("ngram-map-k4v");
        if (NgramModCheck.IsChecked == true) activeSpec.Add("ngram-mod");
        if (NgramCacheCheck.IsChecked == true) activeSpec.Add("ngram-cache");
        Put("spec-type", string.Join(",", activeSpec));

        // 原始 preset 是 active 字典中不在注册表里的键；RawPresetBox 为唯一来源。
        foreach (var key in p.Keys.Where(k => !ActiveKnownPresetKeys.Contains(k)).ToList())
            p.Remove(key);

        Put("load-mode", LoadModeCombo.SelectedIndex switch
        {
            1 => "none", 2 => "mmap", 3 => "mlock", 4 => "mmap+mlock", 5 => "dio", _ => ""
        });
        Put("split-mode", SplitModeValue(SplitModeCombo.SelectedIndex));
        Put("numa", NumaValue(NumaCombo.SelectedIndex));
        Put("rope-scaling", RopeScalingValue(RopeScalingCombo.SelectedIndex));
        Put("reasoning", ReasoningValue(ReasoningCombo.SelectedIndex));
        Put("reasoning-format", ReasoningFormatValue(ReasoningFormatCombo.SelectedIndex));
        Put("no-kv-offload", NoKvOffloadCombo.SelectedIndex switch { 1 => "1", 2 => "0", _ => "" });
        Put("kv-unified", KvUnifiedCombo.SelectedIndex switch { 1 => "on", _ => "" });

        foreach (var line in RawPresetBox.Text.Split('\n'))
        {
            var raw = line.Trim();
            if (raw.Length == 0) continue;
            var eq = raw.IndexOf('=');
            if (eq <= 0) continue;
            var key = raw[..eq].Trim();
            if (key is "model" or "alias") continue;
            p[key] = raw[(eq + 1)..].Trim();
        }
        return p;
    }

    private static int ModeToIndex(MtpMode mode) => mode switch
    {
        MtpMode.Embedded => 1,
        MtpMode.External => 2,
        MtpMode.DFlash => 3,
        MtpMode.DFlash2 => 4,
        MtpMode.DSpark => 5,
        MtpMode.LiliCorr => 6,
        MtpMode.Eagle3 => 7,
        MtpMode.Simple => 8,
        _ => 0
    };

    private static MtpMode IndexToMode(int index) => index switch
    {
        1 => MtpMode.Embedded,
        2 => MtpMode.External,
        3 => MtpMode.DFlash,
        4 => MtpMode.DFlash2,
        5 => MtpMode.DSpark,
        6 => MtpMode.LiliCorr,
        7 => MtpMode.Eagle3,
        8 => MtpMode.Simple,
        _ => MtpMode.None
    };

    private static bool NeedsDraftPath(MtpMode mode) =>
        mode is MtpMode.External or MtpMode.Simple or MtpMode.Eagle3 or MtpMode.DFlash
            or MtpMode.DFlash2 or MtpMode.DSpark or MtpMode.LiliCorr;

    /// <summary>主模型路径失效时只清空本页输入，等待重新填写；不触碰已保存配置。</summary>
    private void ClearPageForMissingPath()
    {
        NameBox.Text = "";
        ModelPathBox.Text = "";
        AliasBox.Text = "";
        CtxBox.Text = "";
        NglBox.Text = "";
        ThreadsBox.Text = "";
        ThreadsBatchBox.Text = "";
        NoKvOffloadCombo.SelectedIndex = 0;
        LoadModeCombo.SelectedIndex = 0;
        SplitModeCombo.SelectedIndex = 0;
        MainGpuBox.Text = "";
        TensorSplitBox.Text = "";
        NumaCombo.SelectedIndex = 0;
        DeviceBox.Text = "";
        NCpuFfnBox.Text = "";
        RopeScalingCombo.SelectedIndex = 0;
        RopeScaleBox.Text = "";
        RopeFreqBaseBox.Text = "";
        RopeFreqScaleBox.Text = "";
        YarnOrigCtxBox.Text = "";
        YarnExtFactorBox.Text = "";
        YarnAttnFactorBox.Text = "";
        YarnBetaSlowBox.Text = "";
        YarnBetaFastBox.Text = "";
        KvUnifiedCombo.SelectedIndex = 0;
        KvUnifiedField.Visibility = Visibility.Collapsed;
        KvUnifiedAutoHint.Visibility = Visibility.Visible;
        SeedBox.Text = "";
        TopKBox.Text = "";
        TopPBox.Text = "";
        MinPBox.Text = "";
        RepeatPenaltyBox.Text = "";
        PresencePenaltyBox.Text = "";
        FrequencyPenaltyBox.Text = "";
        ChatTemplateFileBox.Text = "";
        ReasoningCombo.SelectedIndex = 0;
        ReasoningFormatCombo.SelectedIndex = 0;
        ReasoningBudgetBox.Text = "";
        RawPresetBox.Text = "";
        CacheKBox.Text = "";
        CacheVBox.Text = "";
        SlotsBox.Text = "";
        BatchSizeBox.Text = "";
        UBatchSizeBox.Text = "";
        EnabledCheck.IsChecked = true;
        DisabledCheck.IsChecked = false;

        MtpSpecCombo.SelectedIndex = ModeToIndex(MtpMode.None);
        DraftPathBox.Text = "";
        DraftKBox.Text = "";
        DraftVBox.Text = "";
        DraftNBox.Text = "";
        DraftNglBox.Text = "";
        SpecNUbatchBox.Text = "";
        DraftMoeCpuLayersBox.Text = "";
        DraftNMinBox.Text = "";
        DraftPMinBox.Text = "";
        DraftPSplitBox.Text = "";
        DraftThreadsBox.Text = "";
        DraftThreadsBatchBox.Text = "";
        DraftDeviceBox.Text = "";
        BackendSamplingCombo.SelectedIndex = 0;
        DraftSamplingCombo.SelectedIndex = 0;
        ExtraShardList.Children.Clear();
        NgramSimpleCheck.IsChecked = false;
        NgramMapKCheck.IsChecked = false;
        NgramMapK4vCheck.IsChecked = false;
        NgramModCheck.IsChecked = false;
        NgramCacheCheck.IsChecked = false;
        NgramSimpleNBox.Text = NgramSimpleMBox.Text = NgramSimpleHitsBox.Text = "";
        NgramMapKNBox.Text = NgramMapKMBox.Text = NgramMapKHitsBox.Text = "";
        NgramMapK4vNBox.Text = NgramMapK4vMBox.Text = NgramMapK4vHitsBox.Text = "";
        NgramModMatchBox.Text = NgramModMinBox.Text = NgramModMaxBox.Text = "";
    }

    private void UpdateEnabledGate()
    {
        var enabled = EnabledCheck.IsChecked == true;
        BasicFieldsPanel.IsEnabled = enabled;
        BasicFieldsPanel.Opacity = enabled ? 1.0 : 0.45;
        MtpPanel.IsEnabled = enabled;
        MtpPanel.Opacity = enabled ? 1.0 : 0.45;
        DisabledHint.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        UpdateSpecGate();
    }

    /// <summary>空值锁全部；内嵌锁路径；其余草稿类型解锁路径与公共字段。</summary>
    private void UpdateSpecGate()
    {
        var enabled = EnabledCheck.IsChecked == true;
        var mode = IndexToMode(MtpSpecCombo.SelectedIndex);
        var fields = enabled && mode != MtpMode.None;
        var draftPath = enabled && NeedsDraftPath(mode);
        var supportsPMin = mode is MtpMode.Embedded or MtpMode.External or MtpMode.DFlash
            or MtpMode.DFlash2 or MtpMode.DSpark or MtpMode.LiliCorr;
        var supportsSampling = mode is MtpMode.DFlash2 or MtpMode.DSpark;
        var supportsBackendSampling = mode is not (MtpMode.None or MtpMode.DFlash2 or MtpMode.LiliCorr);
        var draftMoe = fields && GgufInspector.DraftMoeAvailable(
            mode,
            ConfigService.ResolvePath(ModelPathBox.Text.Trim()),
            ConfigService.ResolvePath(DraftPathBox.Text.Trim()));

        MtpSpecCombo.IsEnabled = enabled;
        SpecPathPanel.Visibility = draftPath ? Visibility.Visible : Visibility.Collapsed;
        DraftCommonPanel.Visibility = fields ? Visibility.Visible : Visibility.Collapsed;
        // 探测 + 隐藏：只有草稿上下文成立且草稿 GGUF 为 MOE 时显示。
        DraftMoeToggle.Visibility = draftMoe ? Visibility.Visible : Visibility.Collapsed;
        if (!draftMoe)
        {
            DraftMoePanel.Visibility = Visibility.Collapsed;
            DraftMoeToggle.Content = "▶ Draft MOE";
        }
        DraftPathBox.IsEnabled = draftPath;
        BrowseDraftButton.IsEnabled = draftPath;
        DraftNBox.IsEnabled = fields;
        DraftKBox.IsEnabled = fields;
        DraftVBox.IsEnabled = fields;
        DraftNglBox.IsEnabled = fields;
        SpecNUbatchBox.IsEnabled = fields;
        DraftMoeCpuLayersBox.IsEnabled = draftMoe;

        DraftCommonAdvancedPanel.IsEnabled = fields;
        DraftCommonAdvancedPanel.Opacity = fields ? 1.0 : 0.45;
        DraftPMinPanel.IsEnabled = fields && supportsPMin;
        DraftPMinPanel.Opacity = fields && supportsPMin ? 1.0 : 0.45;
        DraftSamplingPanel.IsEnabled = fields && supportsSampling;
        DraftSamplingPanel.Opacity = fields && supportsSampling ? 1.0 : 0.45;
        BackendSamplingPanel.IsEnabled = fields && supportsBackendSampling;
        BackendSamplingPanel.Opacity = fields && supportsBackendSampling ? 1.0 : 0.45;
    }

    private void AdvancedToggle_Click(object sender, RoutedEventArgs e)
    {
        var open = AdvancedPanel.Visibility != Visibility.Visible;
        AdvancedPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        AdvancedToggle.Content = open ? "▼ 高级" : "▶ 高级";
    }


    private void NgramType_Changed(object sender, RoutedEventArgs e)
    {
        var simple = NgramSimpleCheck.IsChecked == true;
        var mapK = NgramMapKCheck.IsChecked == true;
        var mapK4v = NgramMapK4vCheck.IsChecked == true;
        var mod = NgramModCheck.IsChecked == true;

        NgramSimplePanel.Visibility = simple ? Visibility.Visible : Visibility.Collapsed;
        NgramMapKPanel.Visibility = mapK ? Visibility.Visible : Visibility.Collapsed;
        NgramMapK4vPanel.Visibility = mapK4v ? Visibility.Visible : Visibility.Collapsed;
        NgramModPanel.Visibility = mod ? Visibility.Visible : Visibility.Collapsed;

        if (!simple) NgramSimpleNBox.Text = NgramSimpleMBox.Text = NgramSimpleHitsBox.Text = "";
        if (!mapK) NgramMapKNBox.Text = NgramMapKMBox.Text = NgramMapKHitsBox.Text = "";
        if (!mapK4v) NgramMapK4vNBox.Text = NgramMapK4vMBox.Text = NgramMapK4vHitsBox.Text = "";
        if (!mod) NgramModMatchBox.Text = NgramModMinBox.Text = NgramModMaxBox.Text = "";
    }

    private int EffectiveCtx => _profile.ContextSizeOverrideSet
        ? _profile.ContextSizeOverride : _cfg.ContextSizeSet ? _cfg.ContextSize : 0;
    private int EffectiveNgl => _profile.GpuLayersOverrideSet
        ? _profile.GpuLayersOverride : _cfg.GpuLayersSet ? _cfg.GpuLayers : 0;
    private string EffectiveCacheK => _profile.CacheTypeKOverrideSet
        ? _profile.CacheTypeKOverride ?? "" : _cfg.KvCacheTypeK;
    private string EffectiveCacheV => _profile.CacheTypeVOverrideSet
        ? _profile.CacheTypeVOverride ?? "" : _cfg.KvCacheTypeV;
    private int EffectiveBatch => _profile.BatchSizeOverrideSet
        ? _profile.BatchSizeOverride : _cfg.BatchSizeSet ? _cfg.BatchSize : 2048;
    private int EffectiveUbatch => _profile.UBatchSizeOverrideSet
        ? _profile.UBatchSizeOverride : _cfg.UBatchSizeSet ? _cfg.UBatchSize : 512;

    private ParameterResolution ResolveKvUnified(int? parallel, bool? kvUnified = null) =>
        ParameterEngine.Resolve("preset:kv-unified",
            new ParameterContext(_cfg, _profile, parallel, kvUnified));

    private void UpdateKvUnifiedVisibility()
    {
        int? parallel = int.TryParse(SlotsBox.Text.Trim(), out var slots) && slots >= 0
            ? slots
            : null;
        var resolution = ResolveKvUnified(parallel);
        KvUnifiedField.Visibility = resolution.Visible ? Visibility.Visible : Visibility.Collapsed;
        KvUnifiedAutoHint.Visibility = resolution.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateContextWarning();
    }

    private void UpdateContextWarning()
    {
        int? parallel = int.TryParse(SlotsBox.Text.Trim(), out var slots) && slots >= 0
            ? slots
            : null;
        var kv = ResolveKvUnified(parallel, KvUnifiedCombo.SelectedIndex == 1).Value;
        int? ctx = int.TryParse(CtxBox.Text.Trim(), out var value) && value > 0
            ? value
            : (_cfg.ContextSizeSet && _cfg.ContextSize > 0 ? _cfg.ContextSize : null);
        var warning = ParameterWarnings.ParallelContext(parallel, kv, ctx);
        ContextWarningText.Text = warning ?? "";
        ContextWarningText.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateDefaultLabels()
    {
        CtxLabel.Text = "上下文覆盖";
        NglLabel.Text = "GPU 层数";
        CacheKLabel.Text = "KV Cache K 精度";
        CacheVLabel.Text = "KV Cache V 精度";
        SlotsLabel.Text = "parallel 并发槽位";
        BatchLabel.Text = "batch-size 批大小";
        UBatchLabel.Text = "ubatch 微批大小";
    }

    private void UpdateSpecLabels()
    {
        var mode = IndexToMode(MtpSpecCombo.SelectedIndex);
        ApplySpecTooltips(mode);
        SpecTypeHint.Text = mode switch
        {
            MtpMode.DFlash2 => "DFlash2 需要带 candidate selector 的草稿；p-min 作用于选择器概率。",
            MtpMode.DSpark => "DSpark 使用 Markov head，目前主要支持 Qwen3 主干；p-min 作用于置信度。",
            MtpMode.LiliCorr => "LiliCorr 需要带 candidate scorer 的草稿；p-min 作用于打分概率。",
            MtpMode.DFlash => "DFlash 自动根据草稿元数据识别 DFlash / DFlash2 / LiliCorr。",
            MtpMode.Eagle3 => "EAGLE-3 需要目标模型对应的 EAGLE3 草稿。",
            MtpMode.Simple => "普通独立草稿模型，走标准自回归投机解码。",
            MtpMode.External => "MTP 外挂需要独立 MTP 草稿模型。",
            _ => "内嵌 MTP 使用主模型自带的 nextn / mtp 头，无需草稿路径。"
        };
    }

    private static string ModeLabel(MtpMode mode) => mode switch
    {
        MtpMode.Embedded => "MTP 内嵌",
        MtpMode.External => "MTP 外挂",
        MtpMode.DFlash => "DFlash 自动",
        MtpMode.DFlash2 => "DFlash2",
        MtpMode.DSpark => "DSpark",
        MtpMode.LiliCorr => "LiliCorr",
        MtpMode.Eagle3 => "EAGLE3",
        MtpMode.Simple => "简单草稿",
        _ => "未启用"
    };

    private static string ModeNote(MtpMode mode) => mode == MtpMode.None
        ? "当前未启用投机解码；此参数不会写入 preset。"
        : $"当前类型：{ModeLabel(mode)}。";

    private static string ExternalDraftOnly(MtpMode mode) => mode switch
    {
        MtpMode.None => "当前未启用投机解码；此参数不会写入 preset。",
        MtpMode.Embedded => "当前类型：MTP 内嵌；不使用独立草稿模型，此参数通常不生效。",
        _ => $"当前类型：{ModeLabel(mode)}；仅独立草稿模型生效。"
    };

    private void SetSpecHelp(FrameworkElement label, FrameworkElement input, string text)
    {
        label.ToolTip = text;
        input.ToolTip = text;
    }

    private void ApplySpecTooltips(MtpMode mode)
    {
        var nMax = mode switch
        {
            MtpMode.Embedded or MtpMode.External
                => "每次最多草拟的 token 数。默认 3；受 MTP 头数钳制，实际草稿长度不会超过头数，常用 2~4。",
            MtpMode.DFlash2
                => "每次最多草拟的 token 数。默认 3；DFlash2 一次出块，受块大小钳制，常用 4~7。",
            MtpMode.DFlash
                => "每次最多草拟的 token 数。默认 3；DFlash 一次出块，受块大小钳制，常见 7~15。",
            MtpMode.DSpark or MtpMode.LiliCorr
                => "每次最多草拟的 token 数。默认 3；一次出块并受块大小钳制，按草稿类型和实测调整。",
            MtpMode.None => "当前未启用投机解码；此参数不会写入 preset。",
            _ => "每次最多草拟的 token 数。默认 3；EAGLE3/简单草稿常用 2~4。"
        };
        SetSpecHelp(DraftNLabel, DraftNBox,
            mode == MtpMode.None ? nMax : nMax + " " + ModeNote(mode));

        var nMin = mode switch
        {
            MtpMode.Embedded or MtpMode.External
                => "最少保留的草稿 token 数。默认 0；MTP 头数通常很少，设大容易把整轮草稿全部丢弃，等于关闭投机。",
            MtpMode.DFlash or MtpMode.DFlash2 or MtpMode.DSpark or MtpMode.LiliCorr
                => "最少保留的草稿 token 数。默认 0；块级草稿一次出多个 token，n-min 很少触发，主要用 p-min 截断。",
            MtpMode.None => "当前未启用投机解码；此参数不会写入 preset。",
            _ => "最少保留的草稿 token 数。默认 0；不足 N 个就整轮丢弃，接受率低时可设 1~3。"
        };
        SetSpecHelp(DraftNMinLabel, DraftNMinBox,
            mode == MtpMode.None ? nMin : nMin + " " + ModeNote(mode));

        SetSpecHelp(DraftPSplitLabel, DraftPSplitBox,
            "投机解码分割概率。默认 0.10。当前 llama.cpp 的单链/块草稿实现中通常没有可调效果，不建议用它区分 MTP 和 DFlash2。 " + ModeNote(mode));

        SetSpecHelp(DraftThreadsLabel, DraftThreadsBox,
            "草稿模型线程数；留空使用 llama.cpp 默认。 " + ExternalDraftOnly(mode));
        SetSpecHelp(DraftThreadsBatchLabel, DraftThreadsBatchBox,
            "草稿批处理线程数；留空跟随草稿线程/默认。 " + ExternalDraftOnly(mode));
        SetSpecHelp(DraftDeviceLabel, DraftDeviceBox,
            "草稿设备名，例如 CUDA0；留空自动。 " + ExternalDraftOnly(mode));
        SetSpecHelp(DraftKLabel, DraftKBox,
            "留空跟随主模型 K 精度；仅独立草稿模型使用。 " + ExternalDraftOnly(mode));
        SetSpecHelp(DraftVLabel, DraftVBox,
            "留空跟随主模型 V 精度；仅独立草稿模型使用。 " + ExternalDraftOnly(mode));
        SetSpecHelp(DraftNglLabel, DraftNglBox,
            "草稿 GPU 层数；支持整数、auto、all，留空跟随主模型。 " + ExternalDraftOnly(mode));
        SetSpecHelp(SpecNUbatchLabel, SpecNUbatchBox,
            "草稿 ubatch；留空跟随主模型 ubatch-size。 " + ExternalDraftOnly(mode));
        SetSpecHelp(DraftMoeLabel, DraftMoeCpuLayersBox,
            "草稿 MoE 专家留在系统内存；空=不设置，0=全部，N=前 N 层。 " + ExternalDraftOnly(mode));

        var backend = mode switch
        {
            MtpMode.Embedded or MtpMode.External
                => "草稿后端采样开关；默认启用。MTP 路径有性能回退报告，建议先关闭做 A/B 再决定。",
            MtpMode.Eagle3
                => "草稿后端采样开关；默认启用。EAGLE3 有接受率异常报告，若草稿命中率异常，先关闭此开关对比。",
            MtpMode.DFlash
                => "草稿后端采样开关；默认启用。DFlash 一次出块，采样次数少，收益通常有限。",
            MtpMode.None or MtpMode.DFlash2 or MtpMode.LiliCorr
                => $"当前类型：{ModeLabel(mode)}；该类型不使用 backend sampling，控件已禁用。",
            _ => "草稿后端采样开关；默认启用，通常用于减少 logits 回传。"
        };
        SetSpecHelp(BackendSamplingLabel, BackendSamplingCombo,
            backend + (mode is MtpMode.None or MtpMode.DFlash2 or MtpMode.LiliCorr ? "" : " " + ModeNote(mode)));

        DraftPMinLabel.ToolTip = mode switch
        {
            MtpMode.DFlash2 => "DFlash2 选择器概率阈值。默认 0.00；在第一个低于阈值的 selector 步骤截断 draft。",
            MtpMode.DSpark => "DSpark 接受置信度阈值。默认 0.00；P>0 需要草稿带 confidence head。",
            MtpMode.LiliCorr => "LiliCorr 候选打分器概率阈值。默认 0.00。",
            MtpMode.DFlash or MtpMode.External or MtpMode.Embedded
                => "token 概率截断阈值。默认 0.00；越高越保守。",
            _ => "当前类型不使用 p-min。"
        };
        DraftPMinBox.ToolTip = DraftPMinLabel.ToolTip;
        DraftSamplingLabel.ToolTip = mode is MtpMode.DFlash2 or MtpMode.DSpark
            ? "draft 路径采样方式。默认 greedy；可选 probabilistic。"
            : "当前类型不使用 draft sampling。";
        DraftSamplingCombo.ToolTip = DraftSamplingLabel.ToolTip;

        DraftPathBox.ToolTip = mode switch
        {
            MtpMode.None => "当前未启用投机解码。",
            MtpMode.Embedded => "内嵌 MTP 不使用独立草稿 GGUF。",
            _ => $"外部草稿类型必填。当前类型：{ModeLabel(mode)}。"
        };
    }

    private void MtpSpecCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSpec) return;
        var mode = IndexToMode(MtpSpecCombo.SelectedIndex);
        _lastAcceptedMode = mode;

        var supportsPMin = mode is MtpMode.Embedded or MtpMode.External or MtpMode.DFlash
            or MtpMode.DFlash2 or MtpMode.DSpark or MtpMode.LiliCorr;
        var supportsSampling = mode is MtpMode.DFlash2 or MtpMode.DSpark;
        var supportsBackendSampling = mode is not (MtpMode.None or MtpMode.DFlash2 or MtpMode.LiliCorr);
        if (!supportsPMin) DraftPMinBox.Text = "";
        if (!supportsSampling) DraftSamplingCombo.SelectedIndex = 0;
        if (!supportsBackendSampling) BackendSamplingCombo.SelectedIndex = 0;
        if (mode == MtpMode.None)
        {
            DraftNMinBox.Text = "";
            DraftPSplitBox.Text = "";
            DraftThreadsBox.Text = "";
            DraftThreadsBatchBox.Text = "";
            DraftDeviceBox.Text = "";
            DraftMoeCpuLayersBox.Text = "";
            BackendSamplingCombo.SelectedIndex = 0;
        }

        UpdateSpecGate();
        UpdateSpecLabels();
        // 不在切换时弹窗：校验集中在保存时，避免阻塞交互与自动化测试。
    }

    private void BrowseModel_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "GGUF 模型|*.gguf|所有文件|*.*", FileName = ModelPathBox.Text };
        if (dlg.ShowDialog() == true)
        {
            ModelPathBox.Text = dlg.FileName;
            UpdateMoeHint();
        }
    }

    private void GroupToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string panelName) return;
        if (FindName(panelName) is not FrameworkElement panel) return;

        var open = panel.Visibility != Visibility.Visible;
        panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        var title = button.CommandParameter as string ?? button.Content?.ToString() ?? "";
        button.Content = (open ? "▼ " : "▶ ") + title;
    }

    private static readonly (string Toggle, string Panel, string Title)[] ModelGroups =
    {
        ("ModelGroupMoeToggle", "ModelGroupMoePanel", "MOE 参数"),
        ("ModelGroupParallelToggle", "ModelGroupParallelPanel", "并发"),
        ("ModelGroupBatchToggle", "ModelGroupBatchPanel", "批大小与微批"),
        ("ModelGroupCpuToggle", "ModelGroupCpuPanel", "CPU 与内存"),
        ("ModelGroupGpuToggle", "ModelGroupGpuPanel", "GPU 切分与设备"),
        ("ModelGroupContextToggle", "ModelGroupContextPanel", "上下文扩展"),
        ("ModelGroupSamplingToggle", "ModelGroupSamplingPanel", "生成与采样"),
        ("ModelGroupReasoningToggle", "ModelGroupReasoningPanel", "推理")
    };

    private void ExpandGroupFor(DependencyObject hit)
    {
        foreach (var (toggle, panel, title) in ModelGroups)
        {
            if (FindName(panel) is not FrameworkElement container || !IsInside(hit, container))
                continue;
            if (container.Visibility == Visibility.Visible) continue;
            container.Visibility = Visibility.Visible;
            if (FindName(toggle) is Button button)
                button.Content = "▼ " + title;
        }
    }

    private void ModelParamSearch_Click(object sender, RoutedEventArgs e)
    {
        var query = ModelParamSearchBox.Text.Trim();
        if (query.Length == 0) return;

        var hit = Descendants<TextBlock>(ContentScroll)
            .Where(t => t.Text.Length is > 0 and <= 48)
            .FirstOrDefault(t => t.Text.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (hit is null) return;

        if (IsInside(hit, AdvancedPanel) && AdvancedPanel.Visibility != Visibility.Visible)
        {
            AdvancedPanel.Visibility = Visibility.Visible;
            AdvancedToggle.Content = "▼ 高级";
        }
        ExpandGroupFor(hit);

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
    }

    private static bool IsInside(DependencyObject child, DependencyObject ancestor)
    {
        var current = child;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor)) return true;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return false;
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

    private void UpdateMoeHint()
    {
        var path = ConfigService.ResolvePath(ModelPathBox.Text.Trim());
        if (path.Length == 0 || !File.Exists(path))
        {
            MoeHintText.Text = "主模型能力：选择 GGUF 后自动识别 DENSE / MOE。";
            return;
        }

        var moe = GgufInspector.InspectMoe(path);
        MoeHintText.Text = "主模型能力：" + moe.Summary +
            (moe.IsMoe
                ? "；全局 MoE 参数会写入此模型。"
                : "；全局 MoE 参数会自动跳过此模型。");
    }

    private void BrowseDraft_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "GGUF 模型|*.gguf|所有文件|*.*", FileName = DraftPathBox.Text };
        if (dlg.ShowDialog() == true) DraftPathBox.Text = dlg.FileName;
    }

    private void BrowseChatTemplate_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Jinja 模板|*.jinja;*.jinja2;*.j2;*.txt|所有文件|*.*",
            FileName = ChatTemplateFileBox.Text
        };
        if (dlg.ShowDialog() == true) ChatTemplateFileBox.Text = dlg.FileName;
    }

    private void AddExtraShard_Click(object sender, RoutedEventArgs e) => AddExtraShardRow("");

    private void AddExtraShardRow(string path)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });

        var box = new TextBox
        {
            Style = (Style)FindResource("Input"),
            Text = path,
            ToolTip = "额外 GGUF 分片路径；标准 -00001-of-0000N 分片不需要在这里重复添加。"
        };
        var browse = new Button
        {
            Content = "浏览",
            Style = (Style)FindResource("TinyButton"),
            Margin = new Thickness(8, 0, 0, 0),
            Tag = box
        };
        browse.Click += BrowseExtraShard_Click;
        var remove = new Button
        {
            Content = "删除",
            Style = (Style)FindResource("TinyButton"),
            Margin = new Thickness(8, 0, 0, 0),
            Tag = grid
        };
        remove.Click += RemoveExtraShard_Click;

        Grid.SetColumn(browse, 1);
        Grid.SetColumn(remove, 2);
        grid.Children.Add(box);
        grid.Children.Add(browse);
        grid.Children.Add(remove);
        ExtraShardList.Children.Add(grid);
    }

    private void BrowseExtraShard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TextBox box }) return;
        var dlg = new OpenFileDialog { Filter = "GGUF 模型|*.gguf|所有文件|*.*", FileName = box.Text };
        if (dlg.ShowDialog() == true) box.Text = dlg.FileName;
    }

    private void RemoveExtraShard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Grid row }) ExtraShardList.Children.Remove(row);
    }

    private List<string> CollectExtraShards()
    {
        var result = new List<string>();
        foreach (var grid in ExtraShardList.Children.OfType<Grid>())
        {
            var text = grid.Children.OfType<TextBox>().FirstOrDefault()?.Text.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(text)) result.Add(text);
        }
        return result;
    }

    private static bool LooksLikeStandardSplitShard(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) &&
               name.Contains("-of-", StringComparison.OrdinalIgnoreCase) &&
               name.Contains("-000", StringComparison.OrdinalIgnoreCase);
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

    private static bool TryParseOptional(string text, string field, int min, int max,
        out int value, out bool isSet, out string? error)
    {
        value = 0;
        isSet = false;
        error = null;
        var trimmed = text.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return true;
        if (!int.TryParse(trimmed, out value) || value < min || value > max)
        {
            value = 0;
            error = $"{field} 的合理取值范围：{ConfigValidation.IntRange(min, max)}。";
            return false;
        }
        isSet = true;
        return true;
    }

    private static bool TryParseNgl(string text, out string? value, out string? error)
    {
        value = null;
        error = null;
        var trimmed = text.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return true;
        if (trimmed.Equals("auto", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            value = trimmed.ToLowerInvariant();
            return true;
        }
        if (!int.TryParse(trimmed, out var number) || number < 0)
        {
            error = "GPU 层数的合理取值：0≤整数，或 auto / all。";
            return false;
        }
        value = number.ToString();
        return true;
    }

    private static bool TryParseOptionalDouble(string text, string field, double min, double max,
        out double? value, out string? error)
    {
        value = null;
        error = null;
        var trimmed = text.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return true;
        if (!double.TryParse(trimmed, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) ||
            parsed < min || parsed > max)
        {
            error = $"{field} 的合理取值范围：{min:0.###}≤取值≤{max:0.###}。";
            return false;
        }
        value = parsed;
        return true;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var mode = IndexToMode(MtpSpecCombo.SelectedIndex);
        string? error = null;

        if (!TryParseOptional(CtxBox.Text, "上下文覆盖", 1, int.MaxValue,
                out var ctx, out var ctxSet, out error) ||
            !TryParseNgl(NglBox.Text, out var nglText, out error) ||
            !TryParseOptional(SlotsBox.Text, "并发槽位 parallel", 0, int.MaxValue,
                out var slots, out var slotsSet, out error) ||
            !TryParseOptional(BatchSizeBox.Text, "batch-size", 1, int.MaxValue,
                out var batch, out var batchSet, out error) ||
            !TryParseOptional(MoeCpuLayersBox.Text, "主模型 MOE 专家层数", 0, int.MaxValue,
                out var moeCpuLayers, out var moeCpuLayersSet, out error) ||
            !TryParseOptional(MoeCacheMibBox.Text, "MOE 缓存 MiB", 0, int.MaxValue,
                out var moeCacheMib, out var moeCacheMibSet, out error) ||
            !TryParseOptionalDouble(MoeCacheCpuShareBox.Text, "MOE 缓存 CPU 比例", 0, 1,
                out var moeCacheCpuShare, out error))
        {
            MessageBox.Show(this, error ?? "数值字段非法。", "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryParseOptional(ThreadsBox.Text, "threads", 1, int.MaxValue,
                out var threads, out var threadsSet, out error) ||
            !TryParseOptional(ThreadsBatchBox.Text, "threads-batch", 1, int.MaxValue,
                out var threadsBatch, out var threadsBatchSet, out error) ||
            !TryParseOptional(MainGpuBox.Text, "main-gpu", 0, int.MaxValue,
                out var mainGpu, out var mainGpuSet, out error) ||
            !TryParseOptional(NCpuFfnBox.Text, "n-cpu-ffn", 0, int.MaxValue,
                out var nCpuFfn, out var nCpuFfnSet, out error) ||
            !TryParseOptional(YarnOrigCtxBox.Text, "yarn-orig-ctx", 0, int.MaxValue,
                out var yarnOrigCtx, out var yarnOrigCtxSet, out error) ||
            !TryParseOptionalDouble(YarnExtFactorBox.Text, "yarn-ext-factor", -1, double.MaxValue,
                out var yarnExtFactor, out error) ||
            !TryParseOptionalDouble(YarnAttnFactorBox.Text, "yarn-attn-factor", -1, double.MaxValue,
                out var yarnAttnFactor, out error) ||
            !TryParseOptionalDouble(YarnBetaSlowBox.Text, "yarn-beta-slow", -1, double.MaxValue,
                out var yarnBetaSlow, out error) ||
            !TryParseOptionalDouble(YarnBetaFastBox.Text, "yarn-beta-fast", -1, double.MaxValue,
                out var yarnBetaFast, out error) ||
            !TryParseOptional(SeedBox.Text, "seed", -1, int.MaxValue,
                out var seed, out var seedSet, out error) ||
            !TryParseOptional(TopKBox.Text, "top-k", 0, int.MaxValue,
                out var topK, out var topKSet, out error) ||
            !TryParseOptionalDouble(TopPBox.Text, "top-p", 0, 1,
                out var topP, out error) ||
            !TryParseOptionalDouble(MinPBox.Text, "min-p", 0, 1,
                out var minP, out error) ||
            !TryParseOptionalDouble(RepeatPenaltyBox.Text, "repeat-penalty", 0, double.MaxValue,
                out var repeatPenalty, out error) ||
            !TryParseOptionalDouble(PresencePenaltyBox.Text, "presence-penalty", 0, double.MaxValue,
                out var presencePenalty, out error) ||
            !TryParseOptionalDouble(FrequencyPenaltyBox.Text, "frequency-penalty", 0, double.MaxValue,
                out var frequencyPenalty, out error) ||
            !TryParseOptionalDouble(RopeScaleBox.Text, "rope-scale", 0.000001, double.MaxValue,
                out var ropeScale, out error) ||
            !TryParseOptionalDouble(RopeFreqBaseBox.Text, "rope-freq-base", 0.000001, double.MaxValue,
                out var ropeFreqBase, out error) ||
            !TryParseOptionalDouble(RopeFreqScaleBox.Text, "rope-freq-scale", 0.000001, double.MaxValue,
                out var ropeFreqScale, out error) ||
            !TryParseOptional(ReasoningBudgetBox.Text, "reasoning-budget", -1, int.MaxValue,
                out var reasoningBudget, out var reasoningBudgetSet, out error))
        {
            MessageBox.Show(this, error ?? "数值字段非法。", "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string? tensorSplit = null;
        if (!string.IsNullOrWhiteSpace(TensorSplitBox.Text) &&
            !TryNormalizeTensorSplit(TensorSplitBox.Text.Trim(), out tensorSplit))
        {
            MessageBox.Show(this, "tensor-split 需为逗号分隔的非负数，至少一个大于 0，例如 3,1。",
                "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var device = DeviceBox.Text.Trim();
        if (device.Any(char.IsControl) || device.Contains('[') || device.Contains(']') || device.Contains('='))
        {
            MessageBox.Show(this, "device 不能包含换行、控制字符、方括号或等号。",
                "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var chatTemplateFile = ChatTemplateFileBox.Text.Trim();
        if (chatTemplateFile.Length > 0)
        {
            chatTemplateFile = ConfigService.ResolvePath(chatTemplateFile);
            if (!File.Exists(chatTemplateFile))
            {
                MessageBox.Show(this, $"chat-template-file 不存在：\n{chatTemplateFile}\n请重新选择模板文件。",
                    "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        var rawPreset = RawPresetBox.Text;
        if (!string.IsNullOrWhiteSpace(rawPreset))
        {
            var caps = LlamaCapabilityService.GetAsync(
                ConfigService.ResolvePath(_cfg.LlamaServerPath)).GetAwaiter().GetResult();
            var (_, rawError) = RawPreset.Parse(rawPreset, caps);
            if (rawError is not null)
            {
                MessageBox.Show(this, rawError, "专家参数", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        var finalBatch = batchSet ? batch : EffectiveBatch;
        if (!TryParseOptional(UBatchSizeBox.Text, "ubatch", 1, finalBatch,
                out var ubatch, out var ubatchSet, out error))
        {
            MessageBox.Show(this, error!, "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var finalUbatch = ubatchSet ? ubatch : EffectiveUbatch;

        var draftN = 0;
        var draftNSet = false;
        var draftNUbatch = 0;
        var draftNUbatchSet = false;
        var draftMoe = 0;
        var draftMoeSet = false;
        string? draftNgl = null;
        if (mode != MtpMode.None)
        {
            if (!TryParseOptional(DraftNBox.Text, "draft 长度",
                    1, Math.Max(1, finalBatch - 1), out draftN, out draftNSet, out error) ||
                !TryParseNgl(DraftNglBox.Text, out draftNgl, out error) ||
                !TryParseOptional(SpecNUbatchBox.Text, "draft ubatch",
                    1, finalUbatch, out draftNUbatch, out draftNUbatchSet, out error) ||
                !TryParseOptional(DraftMoeCpuLayersBox.Text, "Draft MOE 内存",
                    0, int.MaxValue, out draftMoe, out draftMoeSet, out error))
            {
                MessageBox.Show(this, error ?? "数值字段非法。", "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        var draftNMin = 0;
        var draftNMinSet = false;
        if (!TryParseOptional(DraftNMinBox.Text, "draft n-min", 0, int.MaxValue,
                out draftNMin, out draftNMinSet, out error) ||
            !TryParseOptionalDouble(DraftPMinBox.Text, "draft p-min", 0, 1,
                out var draftPMin, out error) ||
            !TryParseOptionalDouble(DraftPSplitBox.Text, "draft p-split", 0, 1,
                out var draftPSplit, out error) ||
            !TryParseOptional(DraftThreadsBox.Text, "draft threads", 1, int.MaxValue,
                out var draftThreads, out var draftThreadsSet, out error) ||
            !TryParseOptional(DraftThreadsBatchBox.Text, "draft threads-batch", 1, int.MaxValue,
                out var draftThreadsBatch, out var draftThreadsBatchSet, out error))
        {
            MessageBox.Show(this, error!, "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        int? ParseNgram(TextBox box, string field)
        {
            if (!TryParseOptional(box.Text, field, 1, int.MaxValue, out var v, out var set, out var nErr))
            {
                error ??= nErr;
                return null;
            }
            return set ? v : null;
        }

        var ngramSimpleN = ParseNgram(NgramSimpleNBox, "ngram-simple size-n");
        var ngramSimpleM = ParseNgram(NgramSimpleMBox, "ngram-simple size-m");
        var ngramSimpleHits = ParseNgram(NgramSimpleHitsBox, "ngram-simple min-hits");
        var ngramMapKN = ParseNgram(NgramMapKNBox, "ngram-map-k size-n");
        var ngramMapKM = ParseNgram(NgramMapKMBox, "ngram-map-k size-m");
        var ngramMapKHits = ParseNgram(NgramMapKHitsBox, "ngram-map-k min-hits");
        var ngramMapK4vN = ParseNgram(NgramMapK4vNBox, "ngram-map-k4v size-n");
        var ngramMapK4vM = ParseNgram(NgramMapK4vMBox, "ngram-map-k4v size-m");
        var ngramMapK4vHits = ParseNgram(NgramMapK4vHitsBox, "ngram-map-k4v min-hits");
        var ngramModMatch = ParseNgram(NgramModMatchBox, "ngram-mod n-match");
        var ngramModMin = ParseNgram(NgramModMinBox, "ngram-mod n-min");
        var ngramModMax = ParseNgram(NgramModMaxBox, "ngram-mod n-max");
        if (NgramModCheck.IsChecked == true &&
            ngramModMin is > 0 && ngramModMax is > 0 && ngramModMin > ngramModMax)
            error ??= "ngram-mod 的合理取值范围：n-min≤n-max。";
        if (NgramSimpleCheck.IsChecked == true &&
            ngramSimpleN is > 0 && ngramSimpleM is > 0 && ngramSimpleN > ngramSimpleM)
            error ??= "ngram-simple 的合理取值范围：size-n≤size-m。";
        if (NgramMapKCheck.IsChecked == true &&
            ngramMapKN is > 0 && ngramMapKM is > 0 && ngramMapKN > ngramMapKM)
            error ??= "ngram-map-k 的合理取值范围：size-n≤size-m。";
        if (NgramMapK4vCheck.IsChecked == true &&
            ngramMapK4vN is > 0 && ngramMapK4vM is > 0 && ngramMapK4vN > ngramMapK4vM)
            error ??= "ngram-map-k4v 的合理取值范围：size-n≤size-m。";

        if (error is not null)
        {
            MessageBox.Show(this, error, "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var cacheK = CacheKBox.Text.Trim();
        var cacheV = CacheVBox.Text.Trim();
        var draftK = DraftKBox.Text.Trim();
        var draftV = DraftVBox.Text.Trim();
        if (!ConfigValidation.IsCacheType(cacheK) || !ConfigValidation.IsCacheType(cacheV) ||
            !ConfigValidation.IsCacheType(draftK) || !ConfigValidation.IsCacheType(draftV))
        {
            MessageBox.Show(this, $"KV 精度的合理取值范围：{ConfigValidation.CacheTypeRange}。",
                "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        error = ValidatePaths(ModelPathBox.Text, mode, DraftPathBox.Text,
            out var mainPath, out var draftPath,
            batchSet ? batch : 0, ubatchSet ? ubatch : 0,
            draftNSet ? draftN : 0, draftNUbatchSet ? draftNUbatch : 0,
            draftPMin);
        if (string.IsNullOrWhiteSpace(name)) error ??= "显示名称不能为空。";

        var extraShards = new List<string>();
        foreach (var raw in CollectExtraShards())
        {
            if (raw.Contains(','))
            {
                error ??= "额外分片路径不能包含逗号；preset 的 shard 使用逗号分隔多个路径。";
                break;
            }
            var resolved = ConfigService.ResolvePath(raw);
            if (!File.Exists(resolved))
            {
                error ??= $"额外分片不存在：{resolved}";
                break;
            }
            if (LooksLikeStandardSplitShard(resolved))
            {
                error ??= "标准 -0000N-of-0000M.gguf 分片会自动加载，请不要在额外分片中重复添加。";
                break;
            }
            if (string.Equals(resolved, mainPath, StringComparison.OrdinalIgnoreCase) ||
                extraShards.Contains(resolved, StringComparer.OrdinalIgnoreCase))
            {
                error ??= "额外分片不能与主模型或彼此重复。";
                break;
            }
            extraShards.Add(resolved);
        }

        if (error is not null)
        {
            MessageBox.Show(this, error, "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (DisabledCheck.IsChecked == true)
        {
            _profile.Enabled = false;
            DialogResult = true;
            Close();
            return;
        }

        _profile.Name = name;
        _profile.ModelPath = mainPath;
        _profile.MtpMode = mode;
        _profile.DraftModelPath = NeedsDraftPath(mode) ? draftPath : null;
        _profile.ExtraShards = extraShards;

        var alias = AliasBox.Text.Trim();
        if (name.Any(char.IsControl))
        {
            MessageBox.Show(this, "显示名称不能包含换行或控制字符。",
                "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!string.IsNullOrWhiteSpace(alias) &&
            (alias.Any(char.IsControl) || alias.Contains('[') || alias.Contains(']') || alias.Contains('=')))
        {
            MessageBox.Show(this, "别名不能包含换行、控制字符、方括号或等号。",
                "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var resolvedAlias = string.IsNullOrWhiteSpace(alias) ? _profile.Id : alias;
        if (_cfg.Models.Any(m => !string.Equals(m.Id, _profile.Id, StringComparison.Ordinal) &&
                                 string.Equals(m.Alias, resolvedAlias, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "alias 已被其他模型使用。alias 必须全局唯一，否则 router 无法区分请求。",
                "模型配置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _profile.Alias = resolvedAlias;
        _profile.ContextSizeOverride = ctx;
        _profile.ContextSizeOverrideSet = ctxSet;
        _profile.GpuLayersOverrideText = nglText;
        _profile.GpuLayersOverride = int.TryParse(nglText, out var ngl) ? ngl : 0;
        _profile.GpuLayersOverrideSet = nglText is not null;
        _profile.ThreadsOverride = threadsSet ? threads : null;
        _profile.ThreadsBatchOverride = threadsBatchSet ? threadsBatch : null;
        _profile.NoKvOffloadOverride = FlagValue(NoKvOffloadCombo.SelectedIndex);
        _profile.LoadModeOverride = LoadModeValue(LoadModeCombo.SelectedIndex);
        _profile.SplitModeOverride = SplitModeValue(SplitModeCombo.SelectedIndex);
        _profile.MainGpuOverride = mainGpuSet ? mainGpu : null;
        _profile.TensorSplitOverride = tensorSplit;
        _profile.NumaOverride = NumaValue(NumaCombo.SelectedIndex);
        _profile.DeviceOverride = string.IsNullOrWhiteSpace(device) ? null : device;
        _profile.NCpuFfnOverride = nCpuFfnSet ? nCpuFfn : null;
        _profile.MoeCpuLayersOverride = moeCpuLayersSet ? moeCpuLayers : null;
        _profile.MoeCacheMibOverride = moeCacheMibSet ? moeCacheMib : null;
        _profile.MoeCacheCpuShareOverride = moeCacheCpuShare;
        _profile.RopeScalingOverride = RopeScalingValue(RopeScalingCombo.SelectedIndex);
        _profile.RopeScaleOverride = ropeScale;
        _profile.RopeFreqBaseOverride = ropeFreqBase;
        _profile.RopeFreqScaleOverride = ropeFreqScale;
        _profile.YarnOrigCtxOverride = yarnOrigCtxSet ? yarnOrigCtx : null;
        _profile.YarnExtFactorOverride = yarnExtFactor;
        _profile.YarnAttnFactorOverride = yarnAttnFactor;
        _profile.YarnBetaSlowOverride = yarnBetaSlow;
        _profile.YarnBetaFastOverride = yarnBetaFast;
        var kvResolution = ResolveKvUnified(slotsSet ? slots : null);
        _profile.KvUnifiedOverride = kvResolution.Visible
            ? KvUnifiedCombo.SelectedIndex == 1
            : null;
        _profile.SeedOverride = seedSet ? seed : null;
        _profile.TopKOverride = topKSet ? topK : null;
        _profile.TopPOverride = topP;
        _profile.MinPOverride = minP;
        _profile.RepeatPenaltyOverride = repeatPenalty;
        _profile.PresencePenaltyOverride = presencePenalty;
        _profile.FrequencyPenaltyOverride = frequencyPenalty;
        _profile.ChatTemplateFile = chatTemplateFile.Length > 0 ? chatTemplateFile : null;
        _profile.ReasoningOverride = ReasoningValue(ReasoningCombo.SelectedIndex);
        _profile.ReasoningFormatOverride = ReasoningFormatValue(ReasoningFormatCombo.SelectedIndex);
        _profile.ReasoningBudgetOverride = reasoningBudgetSet ? reasoningBudget : null;
        _profile.RawPreset = string.IsNullOrWhiteSpace(rawPreset) ? null : rawPreset.Trim();
        _profile.BatchSizeOverride = batch;
        _profile.BatchSizeOverrideSet = batchSet;
        _profile.UBatchSizeOverride = ubatch;
        _profile.UBatchSizeOverrideSet = ubatchSet;

        _profile.CacheTypeKOverride = string.IsNullOrWhiteSpace(cacheK) ? null : cacheK;
        _profile.CacheTypeKOverrideSet = !string.IsNullOrWhiteSpace(cacheK);
        _profile.CacheTypeVOverride = string.IsNullOrWhiteSpace(cacheV) ? null : cacheV;
        _profile.CacheTypeVOverrideSet = !string.IsNullOrWhiteSpace(cacheV);
        _profile.ParallelOverride = slotsSet ? slots : null;
        _profile.Enabled = EnabledCheck.IsChecked == true;

        if (mode != MtpMode.None)
        {
            _profile.DraftCacheTypeK = string.IsNullOrWhiteSpace(draftK) ? null : draftK;
            _profile.DraftCacheTypeV = string.IsNullOrWhiteSpace(draftV) ? null : draftV;
            _profile.DraftNMaxOverride = draftN;
            _profile.DraftNMaxOverrideSet = draftNSet;
            _profile.DraftNglOverride = string.IsNullOrWhiteSpace(draftNgl) ? null : draftNgl;
            _profile.SpecDraftNUbatch = draftNUbatch;
            _profile.SpecDraftNUbatchSet = draftNUbatchSet;
            _profile.DraftMoeCpuLayers = draftMoeSet ? draftMoe : null;
        }
        else
        {
            _profile.DraftCacheTypeK = null;
            _profile.DraftCacheTypeV = null;
            _profile.DraftNMaxOverride = 0;
            _profile.DraftNMaxOverrideSet = false;
            _profile.DraftNglOverride = null;
            _profile.SpecDraftNUbatch = 0;
            _profile.SpecDraftNUbatchSet = false;
            _profile.DraftMoeCpuLayers = null;
        }

        var hasDraft = mode != MtpMode.None;
        var supportsPMin = mode is MtpMode.Embedded or MtpMode.External or MtpMode.DFlash
            or MtpMode.DFlash2 or MtpMode.DSpark or MtpMode.LiliCorr;
        var supportsSampling = mode is MtpMode.DFlash2 or MtpMode.DSpark;
        var supportsBackendSampling = mode is not (MtpMode.None or MtpMode.DFlash2 or MtpMode.LiliCorr);

        _profile.DraftNMin = hasDraft && draftNMinSet ? draftNMin : null;
        _profile.DraftPSplit = hasDraft ? draftPSplit : null;
        _profile.DraftThreads = hasDraft && draftThreadsSet ? draftThreads : null;
        _profile.DraftThreadsBatch = hasDraft && draftThreadsBatchSet ? draftThreadsBatch : null;
        _profile.DraftDevice = hasDraft && !string.IsNullOrWhiteSpace(DraftDeviceBox.Text)
            ? DraftDeviceBox.Text.Trim() : null;
        _profile.DraftBackendSampling = hasDraft && supportsBackendSampling
            ? BackendSamplingCombo.SelectedIndex switch { 1 => true, 2 => false, _ => null }
            : null;
        _profile.DraftPMin = supportsPMin ? draftPMin : null;
        _profile.DraftSampling = supportsSampling
            ? (DraftSamplingCombo.SelectedItem as ComboBoxItem)?.Content as string ?? ""
            : "";

        _profile.NgramTypes = new List<string>();
        if (NgramSimpleCheck.IsChecked == true) _profile.NgramTypes.Add("ngram-simple");
        if (NgramMapKCheck.IsChecked == true) _profile.NgramTypes.Add("ngram-map-k");
        if (NgramMapK4vCheck.IsChecked == true) _profile.NgramTypes.Add("ngram-map-k4v");
        if (NgramModCheck.IsChecked == true) _profile.NgramTypes.Add("ngram-mod");
        if (NgramCacheCheck.IsChecked == true) _profile.NgramTypes.Add("ngram-cache");

        _profile.NgramSimpleSizeN = NgramSimpleCheck.IsChecked == true ? ngramSimpleN : null;
        _profile.NgramSimpleSizeM = NgramSimpleCheck.IsChecked == true ? ngramSimpleM : null;
        _profile.NgramSimpleMinHits = NgramSimpleCheck.IsChecked == true ? ngramSimpleHits : null;
        _profile.NgramMapKSizeN = NgramMapKCheck.IsChecked == true ? ngramMapKN : null;
        _profile.NgramMapKSizeM = NgramMapKCheck.IsChecked == true ? ngramMapKM : null;
        _profile.NgramMapKMinHits = NgramMapKCheck.IsChecked == true ? ngramMapKHits : null;
        _profile.NgramMapK4vSizeN = NgramMapK4vCheck.IsChecked == true ? ngramMapK4vN : null;
        _profile.NgramMapK4vSizeM = NgramMapK4vCheck.IsChecked == true ? ngramMapK4vM : null;
        _profile.NgramMapK4vMinHits = NgramMapK4vCheck.IsChecked == true ? ngramMapK4vHits : null;
        _profile.NgramModNMatch = NgramModCheck.IsChecked == true ? ngramModMatch : null;
        _profile.NgramModNMin = NgramModCheck.IsChecked == true ? ngramModMin : null;
        _profile.NgramModNMax = NgramModCheck.IsChecked == true ? ngramModMax : null;

        if (_sandboxParameters is not null || _profile.ActiveParameters is not null)
            SandboxParametersAfterEdit = CaptureSandboxFromUi();

        DialogResult = true;
        Close();
    }

    /// <summary>
    /// 保存前统一校验：主路径、类型专用证据、可选 batch 约束。
    /// 返回 null 表示通过；不弹窗，调用方决定怎么提示。
    /// </summary>
    public static string? ValidatePaths(
        string mainPath,
        MtpMode mode,
        string? draftPath,
        out string resolvedMain,
        out string? resolvedDraft,
        int batchSize = 0,
        int ubatchSize = 0,
        int draftNMax = 0,
        int draftNUbatch = 0,
        double? draftPMin = null)
    {
        resolvedMain = "";
        resolvedDraft = null;

        if (string.IsNullOrWhiteSpace(mainPath))
            return "显示名称与主模型路径不能为空。";

        resolvedMain = ConfigService.ResolvePath(mainPath.Trim());
        if (!File.Exists(resolvedMain))
            return $"主模型文件不存在：{resolvedMain}\n请重新选择存在的 GGUF 文件后再保存。";

        if (batchSize < 0 || ubatchSize < 0 || draftNMax < 0 || draftNUbatch < 0)
            return $"数值字段的合理取值范围：{ConfigValidation.IntRange(0, int.MaxValue)}。";
        if (batchSize > 0 && ubatchSize > 0 && ubatchSize > batchSize)
            return $"ubatch 的合理取值范围：1≤取值≤batch-size（当前 batch-size={batchSize}）。";
        if (batchSize > 0 && draftNMax > 0 && batchSize < 1 + draftNMax)
            return $"投机解码长度的合理取值范围：1≤取值≤batch-size-1（当前 batch-size={batchSize}）。";
        if (ubatchSize > 0 && draftNUbatch > 0 && draftNUbatch > ubatchSize)
            return $"投机解码 ubatch 的合理取值范围：1≤取值≤ubatch（当前 ubatch={ubatchSize}）。";

        if (mode == MtpMode.Embedded)
        {
            if (GgufInspector.InspectMtp(resolvedMain) != MtpEvidence.TensorNames)
                return "未在 GGUF 张量名表中发现 nextn / mtp 权重，不能开启内嵌 MTP。";
            return null;
        }

        if (NeedsDraftPath(mode))
        {
            if (string.IsNullOrWhiteSpace(draftPath))
            {
                return mode switch
                {
                    MtpMode.External => "投机解码类型为 MTP 外挂时，MTP 模型路径不能为空。",
                    MtpMode.DFlash2 => "投机解码类型为 DFlash2 时，DFlash2 模型路径不能为空。",
                    _ => "当前投机解码类型需要填写草稿模型路径。"
                };
            }

            resolvedDraft = ConfigService.ResolvePath(draftPath.Trim());
            if (!File.Exists(resolvedDraft))
                return $"模型文件不存在：{resolvedDraft}\n请重新选择存在的 GGUF 文件后再保存。";

            var caps = GgufInspector.InspectDraft(resolvedDraft);
            switch (mode)
            {
                case MtpMode.DFlash2 when !caps.HasDflashSelector:
                    return "该 GGUF 没有 DFlash2 candidate selector，不能作为 DFlash2 草稿模型。";
                case MtpMode.LiliCorr when !caps.HasLilicorrCandidate:
                    return "该 GGUF 没有 lilicorr.candidate_topk，不能作为 LiliCorr 草稿模型。";
                case MtpMode.DSpark when !caps.HasMarkovHead:
                    return "该 GGUF 没有 markov_w1.weight，不能作为 DSpark 草稿模型。";
                case MtpMode.DSpark when draftPMin is > 0 && !caps.HasConfidenceHead:
                    return "DSpark 的 p-min 大于 0 时需要 confidence head，但该 GGUF 未发现 conf_proj.weight。";
                case MtpMode.DFlash when !caps.IsDFlashArch:
                    return "该 GGUF 不是 dflash 架构，不能用于 DFlash 自动。";
                case MtpMode.External when !caps.HasMtpTensor:
                    return "该 GGUF 未发现 nextn / mtp 张量，不能作为 MTP 外挂草稿。";
                case MtpMode.Eagle3 when caps.IsDFlashArch:
                    return "DFlash 家族草稿不能作为 EAGLE3 使用。";
                case MtpMode.Eagle3 when !caps.HasEagle3Tensor && !caps.HasD2t &&
                                          !caps.Architecture.Contains("eagle", StringComparison.OrdinalIgnoreCase):
                    return "该 GGUF 未发现 EAGLE3 张量、d2t 映射或 eagle 架构标记，不能作为 EAGLE3 草稿。";
                case MtpMode.Simple when caps.IsDFlashArch || caps.HasMarkovHead ||
                                          caps.HasDflashSelector || caps.HasLilicorrCandidate ||
                                          caps.HasMtpTensor || caps.HasEagle3Tensor ||
                                          caps.Architecture.Contains("eagle", StringComparison.OrdinalIgnoreCase):
                    return "该 GGUF 属于其他投机解码草稿类型，不能作为简单草稿使用。";
            }
        }

        return null;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
