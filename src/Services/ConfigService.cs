using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LlamaManager.Services;

/// <summary>模型页的投机解码选择；是否开启、开哪种完全由用户决定。</summary>
public enum MtpMode
{
    /// <summary>不启用投机解码，所有相关参数锁死且不写入 preset。</summary>
    None,

    /// <summary>使用模型自带的内嵌 MTP，不写 model-draft。</summary>
    Embedded,

    /// <summary>使用独立 MTP 模型文件，必须填写 MTP 模型路径。</summary>
    External,

    /// <summary>使用 DFlash2 草稿 GGUF，必须填写 DFlash2 模型路径。</summary>
    DFlash2,

    /// <summary>普通独立草稿模型（draft-simple）。</summary>
    Simple,

    /// <summary>EAGLE-3 草稿模型。</summary>
    Eagle3,

    /// <summary>DFlash 自动识别草稿头。</summary>
    DFlash,

    /// <summary>DSpark 草稿模型。</summary>
    DSpark,

    /// <summary>LiliCorr 草稿模型。</summary>
    LiliCorr
}

public sealed class ModelProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ModelPath { get; set; } = "";
    public string? DraftModelPath { get; set; }
    public string Alias { get; set; } = "";

    /// <summary>该模型由用户选择的 MTP 类型；检测只用于拦截错误选择，不自动开启。</summary>
    public MtpMode MtpMode { get; set; } = MtpMode.None;

    /// <summary>该模型的上下文长度覆盖；ContextSizeOverrideSet=false 表示跟随全局。</summary>
    public int ContextSizeOverride { get; set; }
    public bool ContextSizeOverrideSet { get; set; }

    /// <summary>该模型的 KV Cache K 精度覆盖；CacheTypeKOverrideSet=false 表示跟随全局。</summary>
    public string? CacheTypeKOverride { get; set; }
    public bool CacheTypeKOverrideSet { get; set; }

    /// <summary>该模型的 KV Cache V 精度覆盖；CacheTypeVOverrideSet=false 表示跟随全局。</summary>
    public string? CacheTypeVOverride { get; set; }
    public bool CacheTypeVOverrideSet { get; set; }

    /// <summary>该模型的 MTP K 精度；空表示跟随主模型 K 精度。</summary>
    public string? DraftCacheTypeK { get; set; }

    /// <summary>该模型的 MTP V 精度；空表示跟随主模型 V 精度。</summary>
    public string? DraftCacheTypeV { get; set; }

    /// <summary>该模型的并发槽位覆盖；null=留空(auto)，0=强制 auto，正整数=固定槽位。</summary>
    public int? ParallelOverride { get; set; }

    /// <summary>该模型的 batch-size；BatchSizeOverrideSet=false 表示跟随全局。</summary>
    public int BatchSizeOverride { get; set; }
    public bool BatchSizeOverrideSet { get; set; }

    /// <summary>该模型的 ubatch-size；UBatchSizeOverrideSet=false 表示跟随全局。</summary>
    public int UBatchSizeOverride { get; set; }
    public bool UBatchSizeOverrideSet { get; set; }

    /// <summary>该模型投机解码的 spec-draft-n-max；DraftNMaxOverrideSet=false 表示不写。</summary>
    public int DraftNMaxOverride { get; set; }
    public bool DraftNMaxOverrideSet { get; set; }

    /// <summary>投机解码 GPU 层数；null/空 = 跟随主模型。支持整数、auto、all。</summary>
    public string? DraftNglOverride { get; set; }

    /// <summary>投机解码 ubatch；SpecDraftNUbatchSet=false 表示跟随主模型 ubatch。</summary>
    public int SpecDraftNUbatch { get; set; }
    public bool SpecDraftNUbatchSet { get; set; }

    /// <summary>draft n-min；null = 不写。</summary>
    public int? DraftNMin { get; set; }

    /// <summary>draft p-min；null = 不写。</summary>
    public double? DraftPMin { get; set; }

    /// <summary>draft p-split；null = 不写。</summary>
    public double? DraftPSplit { get; set; }

    /// <summary>draft sampling：greedy / probabilistic；空 = 不写。</summary>
    public string DraftSampling { get; set; } = "";

    /// <summary>按模型覆盖全局高级：null/空 = 继承全局。</summary>
    public int? DraftThreads { get; set; }
    public int? DraftThreadsBatch { get; set; }
    public string? DraftDevice { get; set; }
    public bool? DraftBackendSampling { get; set; }

    /// <summary>主模型 MoE 专家留在内存：null=不设置，0=全部，N=前 N 层。</summary>
    public int? MoeCpuLayersOverride { get; set; }

    /// <summary>主模型 MoE GPU 缓存 MiB；null=不写。</summary>
    public int? MoeCacheMibOverride { get; set; }

    /// <summary>主模型 MoE 缓存未命中 CPU 比例；null=不写。</summary>
    public double? MoeCacheCpuShareOverride { get; set; }

    /// <summary>草稿模型 MoE 专家留在内存：null=不设置，0=全部，N=前 N 层。</summary>
    public int? DraftMoeCpuLayers { get; set; }

    /// <summary>额外 GGUF 分片（无法自动发现的附加 shard）。</summary>
    public List<string> ExtraShards { get; set; } = new();

    /// <summary>选中的 N-gram 类型（可多选）。</summary>
    public List<string> NgramTypes { get; set; } = new();

    public int? NgramModNMatch { get; set; }
    public int? NgramModNMin { get; set; }
    public int? NgramModNMax { get; set; }

    public int? NgramSimpleSizeN { get; set; }
    public int? NgramSimpleSizeM { get; set; }
    public int? NgramSimpleMinHits { get; set; }

    public int? NgramMapKSizeN { get; set; }
    public int? NgramMapKSizeM { get; set; }
    public int? NgramMapKMinHits { get; set; }

    public int? NgramMapK4vSizeN { get; set; }
    public int? NgramMapK4vSizeM { get; set; }
    public int? NgramMapK4vMinHits { get; set; }

    /// <summary>该模型的 GPU 层数覆盖；GpuLayersOverrideSet=false 表示跟随全局。</summary>
    /// <remarks>
    /// 显存被系统其它程序切碎时，权重无法一次性放入连续显存块，
    /// 降低层数（部分层留在内存）可让模型顺利加载。
    /// </remarks>
    public int GpuLayersOverride { get; set; }
    public bool GpuLayersOverrideSet { get; set; }

    /// <summary>模型级 GPU 层数文本值；支持整数、auto、all。空=继承全局。</summary>
    public string? GpuLayersOverrideText { get; set; }

    /// <summary>模型级线程数；null=继承全局。</summary>
    public int? ThreadsOverride { get; set; }

    /// <summary>模型级批处理线程数；null=继承全局。</summary>
    public int? ThreadsBatchOverride { get; set; }

    /// <summary>模型级 KV 卸载开关；null=继承全局。</summary>
    public bool? NoKvOffloadOverride { get; set; }

    /// <summary>模型级 load-mode；null=继承全局。</summary>
    public string? LoadModeOverride { get; set; }

    /// <summary>模型级多 GPU 切分模式；null=继承全局。</summary>
    public string? SplitModeOverride { get; set; }

    /// <summary>模型级主 GPU；null=继承全局。</summary>
    public int? MainGpuOverride { get; set; }

    /// <summary>模型级 tensor-split；null=继承全局。</summary>
    public string? TensorSplitOverride { get; set; }

    /// <summary>模型级 NUMA 策略；null=继承全局。</summary>
    public string? NumaOverride { get; set; }

    /// <summary>模型级设备列表；null=继承全局。</summary>
    public string? DeviceOverride { get; set; }

    /// <summary>模型级 dense FFN CPU 层数；null=继承全局。</summary>
    public int? NCpuFfnOverride { get; set; }

    /// <summary>模型级 RoPE 缩放方式；null=继承全局。</summary>
    public string? RopeScalingOverride { get; set; }

    /// <summary>模型级 RoPE 缩放倍数；null=继承全局。</summary>
    public double? RopeScaleOverride { get; set; }

    /// <summary>模型级 RoPE 基础频率；null=继承全局。</summary>
    public double? RopeFreqBaseOverride { get; set; }

    /// <summary>模型级 RoPE 频率缩放；null=继承全局。</summary>
    public double? RopeFreqScaleOverride { get; set; }

    /// <summary>模型级 YaRN 原始上下文；null=继承全局。</summary>
    public int? YarnOrigCtxOverride { get; set; }

    /// <summary>模型级 YaRN 外推混合因子；null=继承全局。</summary>
    public double? YarnExtFactorOverride { get; set; }

    /// <summary>模型级 YaRN 注意力缩放因子；null=继承全局。</summary>
    public double? YarnAttnFactorOverride { get; set; }

    /// <summary>模型级 YaRN 高频修正 alpha；null=继承全局。</summary>
    public double? YarnBetaSlowOverride { get; set; }

    /// <summary>模型级 YaRN 低频修正 beta；null=继承全局。</summary>
    public double? YarnBetaFastOverride { get; set; }

    /// <summary>模型级统一 KV 缓冲；null=继承全局。</summary>
    public bool? KvUnifiedOverride { get; set; }

    /// <summary>模型级采样随机种子；null=继承全局，-1=每次随机。</summary>
    public int? SeedOverride { get; set; }

    /// <summary>模型级 top-k；null=继承全局，0=禁用。</summary>
    public int? TopKOverride { get; set; }

    /// <summary>模型级 top-p；null=继承全局，1=禁用。</summary>
    public double? TopPOverride { get; set; }

    /// <summary>模型级 min-p；null=继承全局，0=禁用。</summary>
    public double? MinPOverride { get; set; }

    /// <summary>模型级重复惩罚；null=继承全局，1=禁用。</summary>
    public double? RepeatPenaltyOverride { get; set; }

    /// <summary>模型级 presence penalty；null=继承全局，0=禁用。</summary>
    public double? PresencePenaltyOverride { get; set; }

    /// <summary>模型级 frequency penalty；null=继承全局，0=禁用。</summary>
    public double? FrequencyPenaltyOverride { get; set; }

    /// <summary>模型级自定义 chat template 文件；null/空=使用 GGUF 自带模板。</summary>
    public string? ChatTemplateFile { get; set; }

    /// <summary>模型级 reasoning 开关；null=继承全局，取值 on/off/auto。</summary>
    public string? ReasoningOverride { get; set; }

    /// <summary>模型级 reasoning 输出格式；null=继承全局。</summary>
    public string? ReasoningFormatOverride { get; set; }

    /// <summary>模型级 reasoning token 预算；null=继承全局，-1=不限制。</summary>
    public int? ReasoningBudgetOverride { get; set; }

    /// <summary>专家参数：原始 preset 行，保存时按当前 llama-server 能力校验。</summary>
    public string? RawPreset { get; set; }

    /// <summary>active Profile 的模型级参数；仅内存覆盖，不写入 dashboard.json。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, string>? ActiveParameters { get; set; }

    /// <summary>当前 active Profile 名称；仅用于界面显示。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ActiveProfileName { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsProfileActive => ActiveParameters is not null || ActiveProfileName is not null;

    /// <summary>主模型是 DENSE 还是 MOE；由 GGUF 元数据/张量名探测，不写配置。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string MoeSummary => GgufInspector.InspectMoe(ModelPath).Summary;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsMoe => GgufInspector.InspectMoe(ModelPath).IsMoe;

    public bool Enabled { get; set; } = true;
}

/// <summary>参数取值范围与校验文案，供设置页与模型页共用。</summary>
public static class ConfigValidation
{
    public static readonly string[] CacheTypes =
    {
        "f32", "f16", "bf16", "f8_e4m3", "q8_0", "q4_0", "q4_1", "iq4_nl", "q5_0", "q5_1"
    };

    public static bool IsCacheType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        return CacheTypes.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>量化 KV 需要 Flash Attention；f16/f32/bf16 不在此列。</summary>
    public static bool IsQuantizedCacheType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        return v.Equals("q8_0", StringComparison.OrdinalIgnoreCase)
               || v.Equals("q4_0", StringComparison.OrdinalIgnoreCase)
               || v.Equals("q4_1", StringComparison.OrdinalIgnoreCase)
               || v.Equals("iq4_nl", StringComparison.OrdinalIgnoreCase)
               || v.Equals("q5_0", StringComparison.OrdinalIgnoreCase)
               || v.Equals("q5_1", StringComparison.OrdinalIgnoreCase)
               || v.Equals("f8_e4m3", StringComparison.OrdinalIgnoreCase);
    }

    public static string CacheTypeRange =>
        $"{string.Join(" / ", CacheTypes)}";

    public static readonly string[] LoadModes =
    {
        "auto", "none", "mmap", "mlock", "mmap+mlock", "dio"
    };

    public static bool IsLoadMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        return LoadModes.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    public static string? NormalizeLoadMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim().ToLowerInvariant();
        return LoadModes.Contains(v) ? v : null;
    }

    public static string IntRange(int min, int max) => $"{min}≤取值≤{max}";
}

public sealed class AgentSettings
{
    /// <summary>接入所用的模型名（当前模型别名）；留空时自动取当前激活模型。</summary>
    public string Model { get; set; } = "";

    /// <summary>接入所用 API Key；留空时继承主配置的 ApiKey。</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>是否已成功接入（已导出接入信息）。</summary>
    public bool Linked { get; set; }
}

/// <summary>点击窗口关闭按钮时的行为。</summary>
public enum CloseAction
{
    /// <summary>退出程序。</summary>
    Exit,

    /// <summary>隐藏到后台，继续在系统托盘运行。</summary>
    MinimizeToTray
}

public sealed class AppConfig
{
    /// <summary>文件格式版本；缺失按 1 处理。</summary>
    [JsonPropertyOrder(-100)]
    public int SchemaVersion { get; set; } = 1;

    public string LlamaServerPath { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string ApiKey { get; set; } = "";
    public int ContextSize { get; set; }
    public bool ContextSizeSet { get; set; }
    public int GpuLayers { get; set; }
    public bool GpuLayersSet { get; set; }

    /// <summary>全局 GPU 层数文本值；支持整数、auto、all。空=不写。</summary>
    public string? GpuLayersText { get; set; }

    /// <summary>全局线程数；null=不写。</summary>
    public int? Threads { get; set; }

    /// <summary>全局批处理线程数；null=不写。</summary>
    public int? ThreadsBatch { get; set; }

    /// <summary>全局 KV 卸载开关；null=不写。</summary>
    public bool? NoKvOffload { get; set; }

    /// <summary>全局 load-mode；null=不写，交给 llama.cpp 默认 auto。</summary>
    public string? LoadMode { get; set; }

    /// <summary>全局多 GPU 切分模式；null=不写。</summary>
    public string? SplitMode { get; set; }

    /// <summary>全局主 GPU；null=不写。</summary>
    public int? MainGpu { get; set; }

    /// <summary>全局 tensor-split；null=不写。</summary>
    public string? TensorSplit { get; set; }

    /// <summary>全局 NUMA 策略；null=不写。</summary>
    public string? Numa { get; set; }

    /// <summary>全局设备列表；null=不写。</summary>
    public string? Device { get; set; }

    /// <summary>全局 dense FFN CPU 层数；null=不写。</summary>
    public int? NCpuFfn { get; set; }

    /// <summary>全局 RoPE 缩放方式；null=不写。</summary>
    public string? RopeScaling { get; set; }

    /// <summary>全局 RoPE 缩放倍数；null=不写。</summary>
    public double? RopeScale { get; set; }

    /// <summary>全局 RoPE 基础频率；null=不写。</summary>
    public double? RopeFreqBase { get; set; }

    /// <summary>全局 RoPE 频率缩放；null=不写。</summary>
    public double? RopeFreqScale { get; set; }

    /// <summary>全局 YaRN 原始上下文；null=不写。</summary>
    public int? YarnOrigCtx { get; set; }

    /// <summary>全局 YaRN 外推混合因子；null=不写，-1=由模型决定。</summary>
    public double? YarnExtFactor { get; set; }

    /// <summary>全局 YaRN 注意力缩放因子；null=不写，-1=由模型决定。</summary>
    public double? YarnAttnFactor { get; set; }

    /// <summary>全局 YaRN 高频修正 alpha；null=不写，-1=由模型决定。</summary>
    public double? YarnBetaSlow { get; set; }

    /// <summary>全局 YaRN 低频修正 beta；null=不写，-1=由模型决定。</summary>
    public double? YarnBetaFast { get; set; }

    /// <summary>全局采样随机种子；null=不写，-1=每次随机。</summary>
    public int? Seed { get; set; }

    /// <summary>全局 top-k；null=不写，0=禁用。</summary>
    public int? TopK { get; set; }

    /// <summary>全局 top-p；null=不写，1=禁用。</summary>
    public double? TopP { get; set; }

    /// <summary>全局 min-p；null=不写，0=禁用。</summary>
    public double? MinP { get; set; }

    /// <summary>全局重复惩罚；null=不写，1=禁用。</summary>
    public double? RepeatPenalty { get; set; }

    /// <summary>全局 presence penalty；null=不写，0=禁用。</summary>
    public double? PresencePenalty { get; set; }

    /// <summary>全局 frequency penalty；null=不写，0=禁用。</summary>
    public double? FrequencyPenalty { get; set; }

    /// <summary>全局 reasoning 开关；null=不写，取值 on/off/auto。</summary>
    public string? Reasoning { get; set; }

    /// <summary>全局 reasoning 输出格式；null=不写。</summary>
    public string? ReasoningFormat { get; set; }

    /// <summary>全局 reasoning token 预算；null=不写，-1=不限制。</summary>
    public int? ReasoningBudget { get; set; }

    /// <summary>是否由「未读取到配置」产生的空配置；仅用于界面显示，不写入文件。</summary>
    [JsonIgnore]
    public bool IsEmpty { get; set; }

    /// <summary>KV Cache K 精度全局默认。</summary>
    public string KvCacheTypeK { get; set; } = "";
    public bool KvCacheTypeKSet { get; set; }

    /// <summary>KV Cache V 精度全局默认。</summary>
    public string KvCacheTypeV { get; set; } = "";
    public bool KvCacheTypeVSet { get; set; }

    /// <summary>全局 batch-size；BatchSizeSet=false 表示不写。</summary>
    public int BatchSize { get; set; }
    public bool BatchSizeSet { get; set; }

    /// <summary>全局 ubatch-size；UBatchSizeSet=false 表示不写。</summary>
    public int UBatchSize { get; set; }
    public bool UBatchSizeSet { get; set; }

    /// <summary>同时驻留的模型数上限。显存不足时加载新模型会自动卸载旧模型。</summary>
    public int MaxLoadedModels { get; set; }
    public bool MaxLoadedModelsSet { get; set; }

    /// <summary>为新模型预留的显存余量（MiB）。</summary>
    public int MemoryMarginMiB { get; set; }
    public bool MemoryMarginMiBSet { get; set; }

    /// <summary>MoE 专家留在内存：null=不设置，0=全部由 CPU 执行，N=前 N 层由 CPU 执行。</summary>
    public int? MoeCpuLayers { get; set; }

    /// <summary>CPU 上 MoE 专家的 GPU 缓存大小（MiB）；null=不写。</summary>
    public int? MoeCacheMib { get; set; }

    /// <summary>MoE 缓存未命中时由 CPU 计算的比例；null=不写。</summary>
    public double? MoeCacheCpuShare { get; set; }

    public bool AutoStart { get; set; }

    /// <summary>关闭窗口时的行为。</summary>
    public CloseAction CloseAction { get; set; } = CloseAction.MinimizeToTray;

    /// <summary>是否跳过关闭确认提示，直接按 CloseAction 执行。</summary>
    public bool ClosePromptDisabled { get; set; }

    /// <summary>最近一次选择的模型（加载模型窗口的默认项）。</summary>
    public string? SelectedModelId { get; set; }

    public List<ModelProfile> Models { get; set; } = new();

    private AgentSettings _agent = new();

    /// <summary>
    /// Agent 接入配置。
    /// 旧配置文件可能缺此节或把字段写成 null，setter 统一兜底，
    /// 避免后续访问出现空引用。
    /// </summary>
    public AgentSettings Agent
    {
        get => _agent;
        set => _agent = value ?? new AgentSettings();
    }
}

public static class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // 枚举以字符串保存，便于人工查看与编辑配置文件
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// 配置目录：程序所在目录下的 config\，随程序分发，不写入用户 Profile。
    /// 这样把整个程序目录拷走即可带走配置，也方便内网/离线环境部署。
    /// </summary>
    public static string ConfigDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "config");

    public static string ConfigPath { get; } = Path.Combine(ConfigDirectory, "dashboard.json");

    /// <summary>
    /// 默认配置文件：与实时配置（dashboard.json）严格分离。
    /// 「恢复默认」只读它；「保存配置」存为它即替换默认。
    /// 实时配置的自动保存绝不会碰这个文件。
    /// </summary>
    public static string DefaultConfigPath { get; } = Path.Combine(ConfigDirectory, "default.json");

    /// <summary>模型清单（llama-server router preset）：与配置同目录。</summary>
    public static string PresetPath { get; } = Path.Combine(ConfigDirectory, "models.ini");

    public const int CurrentSchemaVersion = 1;
    public static string? LastLoadError { get; private set; }

    /// <summary>
    /// 读取 config\dashboard.json；读不到或解析失败时生成并保存一份空配置。
    /// 空配置不含任何探测值：exe 路径、参数、模型清单全为空。
    /// </summary>
    public static AppConfig LoadOrCreate()
    {
        LastLoadError = null;
        var corrupt = false;
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = Deserialize(json);
                if (cfg is not null)
                {
                    if (cfg.SchemaVersion > CurrentSchemaVersion)
                    {
                        LastLoadError = $"dashboard.json 的 schemaVersion={cfg.SchemaVersion} 高于当前支持的 {CurrentSchemaVersion}";
                        corrupt = true;
                        PreserveCorruptFile(ConfigPath);
                    }
                    else
                    {
                        return cfg;
                    }
                }
                else
                {
                    LastLoadError = "dashboard.json 解析失败或格式不受支持";
                    corrupt = true;
                    PreserveCorruptFile(ConfigPath);
                }
            }
        }
        catch (Exception ex)
        {
            LastLoadError = "dashboard.json 读取失败：" + ex.Message;
            corrupt = true;
            PreserveCorruptFile(ConfigPath);
        }

        var fresh = new AppConfig { IsEmpty = true };
        // 损坏/未来版本文件不自动覆盖；保留原文件与 .corrupt-* 备份，交给用户恢复。
        if (!corrupt) Save(fresh);
        // Save 会把状态标为“已编辑”；首次生成的空文件仍应保持空界面语义。
        fresh.IsEmpty = true;
        return fresh;
    }

    public static void Save(AppConfig cfg)
    {
        // 一旦落盘，就不再是“读不到配置”的空状态；界面下次同步应显示真实值。
        cfg.SchemaVersion = CurrentSchemaVersion;
        cfg.IsEmpty = false;
        Directory.CreateDirectory(ConfigDirectory);
        AtomicFile.WriteAllText(ConfigPath, Serialize(cfg));
    }

    /// <summary>
    /// 把配置序列化为 JSON 文本（供「保存配置」导出到任意路径）。
    /// 序列化在副本上进行，并把程序目录内的路径写成相对路径，
    /// 使导出的配置不绑定当前目录位置。
    /// </summary>
    public static string Serialize(AppConfig cfg)
    {
        var copy = JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(cfg, JsonOptions), JsonOptions);
        if (copy is not null)
        {
            NormalizeConfigPathsForStorage(copy);
            return JsonSerializer.Serialize(copy, JsonOptions);
        }
        return JsonSerializer.Serialize(cfg, JsonOptions);
    }

    private static void PreserveCorruptFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var backup = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Copy(path, backup, overwrite: false);
        }
        catch { }
    }

    /// <summary>
    /// 读取默认配置文件（config\default.json）。
    /// 文件不存在或损坏时返回 null——调用方据此恢复空配置。
    /// </summary>
    public static AppConfig? LoadDefault()
    {
        try
        {
            return File.Exists(DefaultConfigPath)
                ? Deserialize(File.ReadAllText(DefaultConfigPath))
                : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// 从 JSON 文本解析配置（供「加载配置」导入）。
    /// 解析失败返回 null；解析成功后补齐缺失字段的默认值。
    /// </summary>
    public static AppConfig? Deserialize(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (node is not JsonObject obj) return null;
            var version = obj["SchemaVersion"] is JsonValue v && v.TryGetValue<int>(out var parsed)
                ? parsed
                : 1;
            if (version > CurrentSchemaVersion)
            {
                LastLoadError = $"schemaVersion={version} 高于当前支持的 {CurrentSchemaVersion}";
                return null;
            }
            MigrateLegacyJson(obj);
            var cfg = obj.Deserialize<AppConfig>(JsonOptions);
            if (cfg is null) return null;
            cfg.SchemaVersion = version;
            FillDefaults(cfg);
            cfg.IsEmpty = LooksEmpty(cfg);
            return cfg;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>把旧版本 JSON 中仍可映射的字段迁移到当前 schema，并丢弃已废弃字段。</summary>
    private static void MigrateLegacyJson(JsonObject root)
    {
        // 旧版 MoE：CpuMoe + NCpuMoe -> MoeCpuLayers 三态。
        if (root["MoeCpuLayers"] is null)
        {
            var cpuMoe = ReadLegacyBool(root["CpuMoe"]);
            var nCpuMoe = ReadLegacyInt(root["NCpuMoe"]);
            if (cpuMoe == true) root["MoeCpuLayers"] = 0;
            else if (nCpuMoe is > 0) root["MoeCpuLayers"] = nCpuMoe.Value;
        }

        // 旧版单精度 KV -> K/V 双字段。
        var legacyKv = ReadLegacyString(root["KvCacheType"]);
        if (!string.IsNullOrWhiteSpace(legacyKv))
        {
            if (root["KvCacheTypeK"] is null) root["KvCacheTypeK"] = legacyKv;
            if (root["KvCacheTypeV"] is null) root["KvCacheTypeV"] = legacyKv;
            root["KvCacheTypeKSet"] = true;
            root["KvCacheTypeVSet"] = true;
        }

        // 旧版 Slots -> Parallel。
        var legacySlots = ReadLegacyInt(root["Slots"]);
        if (legacySlots is > 0 && ReadLegacyInt(root["Parallel"]) is null or 0)
        {
            root["Parallel"] = legacySlots.Value;
            root["ParallelSet"] = true;
        }

        // 旧版全局 Parallel -> 各模型 ParallelOverride。
        var legacyParallelSet = ReadLegacyBool(root["ParallelSet"]) == true ||
                                ReadLegacyInt(root["Parallel"]) is > 0;
        if (legacyParallelSet && root["Models"] is JsonArray parallelModels)
        {
            var legacyParallel = ReadLegacyInt(root["Parallel"]) ?? 0;
            foreach (var item in parallelModels)
            {
                if (item is not JsonObject model) continue;
                var existingSet = ReadLegacyBool(model["ParallelOverrideSet"]) == true;
                if (existingSet) continue;
                if (ReadLegacyInt(model["ParallelOverride"]) is > 0) continue;
                model["ParallelOverride"] = legacyParallel;
            }
        }

        // 旧版全局 kv-unified -> 已有显式 parallel 的模型。
        if (root["KvUnified"] is JsonValue legacyKvUnifiedNode &&
            legacyKvUnifiedNode.TryGetValue<bool>(out var legacyKvUnified) &&
            root["Models"] is JsonArray kvModels)
        {
            foreach (var item in kvModels)
            {
                if (item is not JsonObject model) continue;
                var parallel = ReadLegacyInt(model["ParallelOverride"]);
                var parallelSet = ReadLegacyBool(model["ParallelOverrideSet"]) == true;
                if (!parallelSet || parallel is null) continue;
                if (model["KvUnifiedOverride"] is null)
                    model["KvUnifiedOverride"] = legacyKvUnified;
            }
        }

        // 清理旧 ParallelOverrideSet：false 表示从未设置，true 保留已有数值（包括 0）。
        if (root["Models"] is JsonArray parallelFlagModels)
        {
            foreach (var item in parallelFlagModels)
            {
                if (item is not JsonObject model) continue;
                if (model["ParallelOverrideSet"] is not null &&
                    ReadLegacyBool(model["ParallelOverrideSet"]) != true)
                    model.Remove("ParallelOverride");
                model.Remove("ParallelOverrideSet");
            }
        }

        // 旧版 no-mmap + mlock -> load-mode。
        if (root["LoadMode"] is null)
        {
            var mapped = MapLegacyLoadMode(root["NoMmap"], root["Mlock"]);
            if (mapped is not null) root["LoadMode"] = mapped;
        }

        var globalEmbedded = ReadLegacyBool(root["MtpEmbedded"]) == true;
        var globalDraftN = ReadLegacyInt(root["DraftN"]);
        var globalDraftK = ReadLegacyString(root["MtpDraftTypeK"]);
        var globalDraftV = ReadLegacyString(root["MtpDraftTypeV"]);
        var globalDraftNgl = ReadLegacyInt(root["MtpDraftNgl"]);
        var globalDraftMoe = ReadLegacyInt(root["DraftMoeCpuLayers"]);

        if (root["Models"] is JsonArray models)
        {
            foreach (var item in models)
            {
                if (item is not JsonObject model) continue;

                // 旧版 DraftNglOverride 是整数；0 表示跟随主模型。
                if (model["DraftNglOverride"] is JsonValue nglValue &&
                    nglValue.TryGetValue<int>(out var legacyNgl))
                {
                    if (legacyNgl > 0) model["DraftNglOverride"] = legacyNgl.ToString();
                    else model.Remove("DraftNglOverride");
                }

                var useMtp = ReadLegacyBool(model["UseMtp"]) == true;
                var hasDraft = !string.IsNullOrWhiteSpace(ReadLegacyString(model["DraftModelPath"]));
                if (model["MtpMode"] is null && (useMtp || globalEmbedded))
                    model["MtpMode"] = hasDraft ? "External" : "Embedded";

                if (globalDraftMoe is not null && model["MtpMode"] is not null &&
                    model["DraftMoeCpuLayers"] is null)
                    model["DraftMoeCpuLayers"] = globalDraftMoe.Value;

                if (globalEmbedded && model["MtpMode"] is not null)
                {
                    if (globalDraftN is > 0 && ReadLegacyInt(model["DraftNMaxOverride"]) is null or 0)
                    {
                        model["DraftNMaxOverride"] = globalDraftN.Value;
                        model["DraftNMaxOverrideSet"] = true;
                    }
                    if (!string.IsNullOrWhiteSpace(globalDraftK) &&
                        string.IsNullOrWhiteSpace(ReadLegacyString(model["DraftCacheTypeK"])))
                        model["DraftCacheTypeK"] = globalDraftK;
                    if (!string.IsNullOrWhiteSpace(globalDraftV) &&
                        string.IsNullOrWhiteSpace(ReadLegacyString(model["DraftCacheTypeV"])))
                        model["DraftCacheTypeV"] = globalDraftV;
                    if (globalDraftNgl is > 0 && model["DraftNglOverride"] is null)
                        model["DraftNglOverride"] = globalDraftNgl.Value.ToString();
                }

                // 旧版模型级 no-mmap/mlock -> load-mode。
                if (model["LoadModeOverride"] is null)
                {
                    var mapped = MapLegacyLoadMode(model["NoMmapOverride"], model["MlockOverride"]);
                    if (mapped is not null) model["LoadModeOverride"] = mapped;
                }

                // 旧版 SlotsOverride -> ParallelOverride。
                if (model["ParallelOverride"] is null)
                {
                    var slots = ReadLegacyInt(model["SlotsOverride"]);
                    if (slots is > 0)
                    {
                        model["ParallelOverride"] = slots.Value;
                    }
                }

                // 旧 UseMtp 已被 MtpMode 取代。
                model.Remove("UseMtp");
            }
        }

        // 已废弃字段：从内存 JSON 中移除，后续保存不会回写。
        foreach (var key in new[]
                 {
                     "CpuMoe", "NCpuMoe", "NCpuMoeSet",
                     "MtpEmbedded", "DraftN", "MtpDraftTypeK", "MtpDraftTypeV", "MtpDraftNgl",
                     "DraftMoeCpuLayers", "Slots", "KvCacheType", "Parallel", "ParallelSet", "KvUnified",
                     "NoMmap", "Mlock", "FlashAttn", "NoMmapOverride", "MlockOverride",
                     "SlotsOverride", "SlotsOverrideSet", "ParallelOverrideSet"
                 })
            root.Remove(key);
    }

    private static string? MapLegacyLoadMode(JsonNode? noMmapNode, JsonNode? mlockNode)
    {
        var noMmap = ReadLegacyBool(noMmapNode);
        var mlock = ReadLegacyBool(mlockNode);
        if (noMmap is null && mlock is null) return null;
        if (noMmap == true && mlock == true) return "mlock";
        if (noMmap == true) return "none";
        if (mlock == true) return "mmap+mlock";
        return "auto";
    }

    private static bool? ReadLegacyBool(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<bool>(out var b)) return b;
        if (value.TryGetValue<int>(out var i)) return i != 0;
        return null;
    }

    private static int? ReadLegacyInt(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<int>(out var i)) return i;
        if (value.TryGetValue<long>(out var l) && l is >= int.MinValue and <= int.MaxValue) return (int)l;
        return null;
    }

    private static string? ReadLegacyString(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        return value.TryGetValue<string>(out var text) ? text : null;
    }

    /// <summary>
    /// 路径解析：配置中的相对路径以程序目录为基准解析为绝对路径；
    /// 绝对路径若已失效（如程序目录从 D:\AI_COD 搬到 D:\LlamaManager），
    /// 尝试把盘符后的相对部分映射到当前程序目录下。
    /// </summary>
    public static string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        try
        {
            if (!Path.IsPathRooted(path))
                return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));

            if (File.Exists(path)) return path;

            // 程序目录搬家迁移：旧绝对路径形如 "旧盘符:\旧程序根\相对部分"。
            // 逐级剥掉前导目录段，直到某一级在当前程序目录下真实存在为止
            //（只有命中真实文件才采用，不会瞎猜）。
            var root = Path.GetPathRoot(path) ?? "";
            var tail = path.Substring(root.Length).TrimStart('\\', '/').Replace('/', '\\');
            if (tail.Length > 0)
            {
                var segments = tail.Split('\\', StringSplitOptions.RemoveEmptyEntries);
                for (var skip = 0; skip < segments.Length; skip++)
                {
                    var candidate = Path.Combine(AppContext.BaseDirectory, string.Join("\\", segments.Skip(skip)));
                    if (File.Exists(candidate)) return candidate;
                }
            }

            return path;
        }
        catch { return path; }
    }

    /// <summary>
    /// 路径存储：位于程序目录内的路径保存为相对路径，
    /// 使整个程序目录改名 / 搬家后配置依然有效。
    /// </summary>
    public static string StorePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        try
        {
            // 相对路径必须以程序目录为基准；不能用当前工作目录，
            // 否则从别的目录启动程序会把配置里的路径写偏。
            var full = Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
            var appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
            if (full.StartsWith(appDir, StringComparison.OrdinalIgnoreCase))
                return full.Substring(appDir.Length).TrimStart('\\', '/').Replace('/', '\\');
            return full;
        }
        catch { return path; }
    }

    /// <summary>加载后的路径解析：相对路径转绝对，失效的旧绝对路径尝试迁移。</summary>
    private static void ResolveConfigPaths(AppConfig cfg)
    {
        cfg.LlamaServerPath = ResolvePath(cfg.LlamaServerPath);

        foreach (var m in cfg.Models)
        {
            m.ModelPath = ResolvePath(m.ModelPath);
            if (m.DraftModelPath is not null)
                m.DraftModelPath = ResolvePath(m.DraftModelPath);
            if (m.ChatTemplateFile is not null)
                m.ChatTemplateFile = ResolvePath(m.ChatTemplateFile);
            for (var i = 0; i < m.ExtraShards.Count; i++)
                m.ExtraShards[i] = ResolvePath(m.ExtraShards[i]);
        }
    }

    /// <summary>存储前的路径相对化：程序目录内的路径一律写成相对路径。</summary>
    private static void NormalizeConfigPathsForStorage(AppConfig cfg)
    {
        cfg.LlamaServerPath = StorePath(cfg.LlamaServerPath);
        foreach (var m in cfg.Models)
        {
            m.ModelPath = StorePath(m.ModelPath);
            if (m.DraftModelPath is not null)
                m.DraftModelPath = StorePath(m.DraftModelPath);
            if (m.ChatTemplateFile is not null)
                m.ChatTemplateFile = StorePath(m.ChatTemplateFile);
            for (var i = 0; i < m.ExtraShards.Count; i++)
                m.ExtraShards[i] = StorePath(m.ExtraShards[i]);
        }
    }

    /// <summary>文件内容是否为空配置：用于让自动生成的空文件继续显示空参数。</summary>
    private static bool LooksEmpty(AppConfig cfg)
    {
        return cfg.Models.Count == 0
            && string.IsNullOrWhiteSpace(cfg.LlamaServerPath)
            && string.IsNullOrWhiteSpace(cfg.Host)
            && cfg.Port == 0
            && string.IsNullOrWhiteSpace(cfg.ApiKey)
            && !cfg.ContextSizeSet
            && !cfg.GpuLayersSet
            && string.IsNullOrWhiteSpace(cfg.GpuLayersText)
            && cfg.Threads is null && cfg.ThreadsBatch is null
            && cfg.NoKvOffload is null && cfg.LoadMode is null
            && cfg.SplitMode is null && cfg.MainGpu is null && cfg.TensorSplit is null
            && cfg.Numa is null && cfg.Device is null && cfg.NCpuFfn is null
            && cfg.RopeScaling is null && cfg.RopeScale is null
            && cfg.RopeFreqBase is null && cfg.RopeFreqScale is null && cfg.YarnOrigCtx is null
            && cfg.YarnExtFactor is null && cfg.YarnAttnFactor is null
            && cfg.YarnBetaSlow is null && cfg.YarnBetaFast is null
            && cfg.Seed is null && cfg.TopK is null
            && cfg.TopP is null && cfg.MinP is null && cfg.RepeatPenalty is null
            && cfg.PresencePenalty is null && cfg.FrequencyPenalty is null
            && cfg.Reasoning is null && cfg.ReasoningFormat is null && cfg.ReasoningBudget is null
            && !cfg.KvCacheTypeKSet
            && !cfg.KvCacheTypeVSet
            && !cfg.BatchSizeSet
            && !cfg.UBatchSizeSet
            && !cfg.MaxLoadedModelsSet
            && !cfg.MemoryMarginMiBSet
            && cfg.MoeCpuLayers is null
            && cfg.MoeCacheMib is null
            && cfg.MoeCacheCpuShare is null
            && string.IsNullOrWhiteSpace(cfg.SelectedModelId);
    }

    private static void FillDefaults(AppConfig cfg)
    {
        cfg.Models ??= new List<ModelProfile>();

        // 旧配置没有 *Set 标记：非零/非空按"用户显式设置"迁移；0/空保持未设置。
        cfg.ContextSizeSet |= cfg.ContextSize != 0;
        cfg.GpuLayersSet |= cfg.GpuLayers != 0;
        cfg.KvCacheTypeKSet |= !string.IsNullOrWhiteSpace(cfg.KvCacheTypeK);
        cfg.KvCacheTypeVSet |= !string.IsNullOrWhiteSpace(cfg.KvCacheTypeV);
        cfg.LoadMode = ConfigValidation.NormalizeLoadMode(cfg.LoadMode);
        cfg.BatchSizeSet |= cfg.BatchSize != 0;
        cfg.UBatchSizeSet |= cfg.UBatchSize != 0;
        cfg.MaxLoadedModelsSet |= cfg.MaxLoadedModels != 0;
        cfg.MemoryMarginMiBSet |= cfg.MemoryMarginMiB != 0;

        // 旧配置文件可能没有 Agent 节，或其中的字段为 null：
        // 补齐默认值，避免后续访问空引用。
        cfg.Agent.Model ??= "";
        cfg.Agent.ApiKey ??= "";

        foreach (var m in cfg.Models)
        {
            m.NgramTypes ??= new List<string>();
            m.ExtraShards ??= new List<string>();
        }

        // 路径解析与旧目录迁移
        ResolveConfigPaths(cfg);

        foreach (var m in cfg.Models)
        {
            if (string.IsNullOrWhiteSpace(m.Alias))
                m.Alias = m.Id;

            m.ContextSizeOverrideSet |= m.ContextSizeOverride != 0;
            m.GpuLayersOverrideSet |= m.GpuLayersOverride != 0;
            m.CacheTypeKOverrideSet |= !string.IsNullOrWhiteSpace(m.CacheTypeKOverride);
            m.CacheTypeVOverrideSet |= !string.IsNullOrWhiteSpace(m.CacheTypeVOverride);
            m.LoadModeOverride = ConfigValidation.NormalizeLoadMode(m.LoadModeOverride);
            m.BatchSizeOverrideSet |= m.BatchSizeOverride != 0;
            m.UBatchSizeOverrideSet |= m.UBatchSizeOverride != 0;
            m.DraftNMaxOverrideSet |= m.DraftNMaxOverride != 0;
            m.SpecDraftNUbatchSet |= m.SpecDraftNUbatch != 0;
            m.NgramTypes ??= new List<string>();
            m.ExtraShards ??= new List<string>();

        }
    }
}
