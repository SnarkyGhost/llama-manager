using System.Globalization;
using System.IO;

namespace LlamaManager.Services;

/// <summary>
/// preset 参数生成计划。所有模型级 preset 行按注册表的 PresetKey 生成，
/// 值来源集中在本文件；RouterService 只负责结构头、active 覆盖和 raw preset。
/// </summary>
public static class ParameterPresetBuilder
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string? Num(double? value) =>
        value?.ToString("0.###", Inv);

    private static string? CtxValue(AppConfig cfg, ModelProfile m)
    {
        var set = m.ContextSizeOverrideSet || cfg.ContextSizeSet;
        var value = m.ContextSizeOverrideSet ? m.ContextSizeOverride : cfg.ContextSize;
        return set && value > 0 ? value.ToString(Inv) : null;
    }

    private static string? NglValue(AppConfig cfg, ModelProfile m)
    {
        var text = m.GpuLayersOverrideText;
        if (string.IsNullOrWhiteSpace(text) && m.GpuLayersOverrideSet)
            text = m.GpuLayersOverride.ToString(Inv);
        if (string.IsNullOrWhiteSpace(text)) text = cfg.GpuLayersText;
        if (string.IsNullOrWhiteSpace(text) && cfg.GpuLayersSet)
            text = cfg.GpuLayers.ToString(Inv);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? Threads(AppConfig cfg, ModelProfile m)
        => (m.ThreadsOverride ?? cfg.Threads) is > 0 and var v ? v.ToString(Inv) : null;

    private static string? ThreadsBatch(AppConfig cfg, ModelProfile m)
        => (m.ThreadsBatchOverride ?? cfg.ThreadsBatch) is > 0 and var v ? v.ToString(Inv) : null;

    private static string? NoKvOffload(AppConfig cfg, ModelProfile m)
    {
        var value = m.NoKvOffloadOverride ?? cfg.NoKvOffload;
        return value is null ? null : value.Value ? "1" : "0";
    }

    private static string? LoadMode(AppConfig cfg, ModelProfile m)
        => m.LoadModeOverride ?? cfg.LoadMode;

    private static string? SplitMode(AppConfig cfg, ModelProfile m)
        => m.SplitModeOverride ?? cfg.SplitMode;

    private static string? MainGpu(AppConfig cfg, ModelProfile m)
    {
        var value = m.MainGpuOverride ?? cfg.MainGpu;
        return value is >= 0 ? value.Value.ToString(Inv) : null;
    }

    private static string? TensorSplit(AppConfig cfg, ModelProfile m)
        => m.TensorSplitOverride ?? cfg.TensorSplit;

    private static string? Numa(AppConfig cfg, ModelProfile m)
        => m.NumaOverride ?? cfg.Numa;

    private static string? Device(AppConfig cfg, ModelProfile m)
        => m.DeviceOverride ?? cfg.Device;

    private static string? NCpuFfn(AppConfig cfg, ModelProfile m)
    {
        var value = m.NCpuFfnOverride ?? cfg.NCpuFfn;
        return value is >= 0 ? value.Value.ToString(Inv) : null;
    }

    private static string? RopeScaling(AppConfig cfg, ModelProfile m)
        => m.RopeScalingOverride ?? cfg.RopeScaling;

    private static string? RopeScale(AppConfig cfg, ModelProfile m)
        => (m.RopeScaleOverride ?? cfg.RopeScale) is > 0 and var v ? Num(v) : null;

    private static string? RopeFreqBase(AppConfig cfg, ModelProfile m)
        => (m.RopeFreqBaseOverride ?? cfg.RopeFreqBase) is > 0 and var v ? Num(v) : null;

    private static string? RopeFreqScale(AppConfig cfg, ModelProfile m)
        => (m.RopeFreqScaleOverride ?? cfg.RopeFreqScale) is > 0 and var v ? Num(v) : null;

    private static string? YarnOrigCtx(AppConfig cfg, ModelProfile m)
        => (m.YarnOrigCtxOverride ?? cfg.YarnOrigCtx) is >= 0 and var v ? v.ToString(Inv) : null;

    private static string? YarnExtFactor(AppConfig cfg, ModelProfile m)
        => (m.YarnExtFactorOverride ?? cfg.YarnExtFactor) is >= -1 and var v ? Num(v) : null;

    private static string? YarnAttnFactor(AppConfig cfg, ModelProfile m)
        => (m.YarnAttnFactorOverride ?? cfg.YarnAttnFactor) is >= -1 and var v ? Num(v) : null;

    private static string? YarnBetaSlow(AppConfig cfg, ModelProfile m)
        => (m.YarnBetaSlowOverride ?? cfg.YarnBetaSlow) is >= -1 and var v ? Num(v) : null;

    private static string? YarnBetaFast(AppConfig cfg, ModelProfile m)
        => (m.YarnBetaFastOverride ?? cfg.YarnBetaFast) is >= -1 and var v ? Num(v) : null;

    private static string? Seed(AppConfig cfg, ModelProfile m)
        => (m.SeedOverride ?? cfg.Seed) is { } v ? v.ToString(Inv) : null;

    private static string? TopK(AppConfig cfg, ModelProfile m)
        => (m.TopKOverride ?? cfg.TopK) is { } v ? v.ToString(Inv) : null;

    private static string? TopP(AppConfig cfg, ModelProfile m)
        => (m.TopPOverride ?? cfg.TopP) is { } v ? Num(v) : null;

    private static string? MinP(AppConfig cfg, ModelProfile m)
        => (m.MinPOverride ?? cfg.MinP) is { } v ? Num(v) : null;

    private static string? RepeatPenalty(AppConfig cfg, ModelProfile m)
        => (m.RepeatPenaltyOverride ?? cfg.RepeatPenalty) is { } v ? Num(v) : null;

    private static string? PresencePenalty(AppConfig cfg, ModelProfile m)
        => (m.PresencePenaltyOverride ?? cfg.PresencePenalty) is { } v ? Num(v) : null;

    private static string? FrequencyPenalty(AppConfig cfg, ModelProfile m)
        => (m.FrequencyPenaltyOverride ?? cfg.FrequencyPenalty) is { } v ? Num(v) : null;

    private static string? ChatTemplate(AppConfig cfg, ModelProfile m)
    {
        var path = m.ChatTemplateFile;
        return !string.IsNullOrWhiteSpace(path) && File.Exists(path)
            ? path.Replace('\\', '/')
            : null;
    }

    private static string? Reasoning(AppConfig cfg, ModelProfile m)
        => m.ReasoningOverride ?? cfg.Reasoning;

    private static string? ReasoningFormat(AppConfig cfg, ModelProfile m)
        => m.ReasoningFormatOverride ?? cfg.ReasoningFormat;

    private static string? ReasoningBudget(AppConfig cfg, ModelProfile m)
        => (m.ReasoningBudgetOverride ?? cfg.ReasoningBudget) is { } v ? v.ToString(Inv) : null;

    private static string? Batch(AppConfig cfg, ModelProfile m)
    {
        var set = m.BatchSizeOverrideSet || cfg.BatchSizeSet;
        var value = m.BatchSizeOverrideSet ? m.BatchSizeOverride : cfg.BatchSize;
        return set && value > 0 ? value.ToString(Inv) : null;
    }

    private static string? UBatch(AppConfig cfg, ModelProfile m)
    {
        var set = m.UBatchSizeOverrideSet || cfg.UBatchSizeSet;
        var value = m.UBatchSizeOverrideSet ? m.UBatchSizeOverride : cfg.UBatchSize;
        return set && value > 0 ? value.ToString(Inv) : null;
    }

    private static string? CacheK(AppConfig cfg, ModelProfile m)
    {
        var set = m.CacheTypeKOverrideSet || cfg.KvCacheTypeKSet;
        var value = m.CacheTypeKOverrideSet ? m.CacheTypeKOverride : cfg.KvCacheTypeK;
        return set && !string.IsNullOrWhiteSpace(value) ? value : null;
    }

    private static string? CacheV(AppConfig cfg, ModelProfile m)
    {
        var set = m.CacheTypeVOverrideSet || cfg.KvCacheTypeVSet;
        var value = m.CacheTypeVOverrideSet ? m.CacheTypeVOverride : cfg.KvCacheTypeV;
        return set && !string.IsNullOrWhiteSpace(value) ? value : null;
    }

    private static string? Parallel(ModelProfile m)
        => m.ParallelOverride is > 0 ? m.ParallelOverride.Value.ToString(Inv) : null;

    private static string? Shard(ModelProfile m)
        => m.ExtraShards.Count > 0
            ? string.Join(",", m.ExtraShards.Select(p => p.Replace('\\', '/')))
            : null;

    private static string DraftSpecType(ModelProfile m) => m.MtpMode switch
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

    private static bool NeedsDraftPath(MtpMode mode) => mode is MtpMode.External or MtpMode.Simple
        or MtpMode.Eagle3 or MtpMode.DFlash or MtpMode.DFlash2 or MtpMode.DSpark or MtpMode.LiliCorr;

    private static List<string> SpecTypes(ModelProfile m)
    {
        var result = new List<string>();
        var draftType = DraftSpecType(m);
        var validPath = !string.IsNullOrWhiteSpace(m.DraftModelPath) && File.Exists(m.DraftModelPath);
        if (draftType.Length > 0 && (!NeedsDraftPath(m.MtpMode) || validPath))
            result.Add(draftType);

        foreach (var ngram in m.NgramTypes)
        {
            if (!string.IsNullOrWhiteSpace(ngram) &&
                !result.Contains(ngram, StringComparer.OrdinalIgnoreCase))
                result.Add(ngram);
        }
        return result;
    }

    private static string SpecDesc(ModelProfile m, List<string> specTypes)
    {
        if (specTypes.Count == 0) return "未启用";
        var draftDesc = m.MtpMode switch
        {
            MtpMode.Embedded => "MTP 内嵌",
            MtpMode.External => $"MTP 外挂（{Path.GetFileNameWithoutExtension(m.DraftModelPath)}）",
            MtpMode.Simple => "简单草稿",
            MtpMode.Eagle3 => "EAGLE3",
            MtpMode.DFlash => "DFlash 自动",
            MtpMode.DFlash2 => $"DFlash2（{Path.GetFileNameWithoutExtension(m.DraftModelPath)}）",
            MtpMode.DSpark => $"DSpark（{Path.GetFileNameWithoutExtension(m.DraftModelPath)}）",
            MtpMode.LiliCorr => $"LiliCorr（{Path.GetFileNameWithoutExtension(m.DraftModelPath)}）",
            _ => ""
        };
        var ngramCount = m.NgramTypes.Count(x => !string.IsNullOrWhiteSpace(x));
        return draftDesc.Length > 0
            ? ngramCount > 0 ? $"{draftDesc} + N-gram×{ngramCount}" : draftDesc
            : $"N-gram×{ngramCount}";
    }

    public static (List<string> Standard, List<string> Spec, string SpecDescription) Build(
        AppConfig cfg, ModelProfile m)
    {
        var context = new ParameterContext(cfg, m, m.ParallelOverride);
        var standard = new List<string>();
        var spec = new List<string>();

        void Add(List<string> target, string catalogKey, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var definition = ParameterCatalog.FindByKey(catalogKey)
                ?? throw new InvalidOperationException($"未登记参数：{catalogKey}");
            var presetKey = definition.PresetKey
                ?? throw new InvalidOperationException($"参数没有 PresetKey：{catalogKey}");
            target.Add($"{presetKey} = {value}");
        }

        Add(standard, "preset:ctx-size", CtxValue(cfg, m));
        Add(standard, "preset:n-gpu-layers", NglValue(cfg, m));
        Add(standard, "preset:threads", Threads(cfg, m));
        Add(standard, "preset:threads-batch", ThreadsBatch(cfg, m));
        Add(standard, "preset:no-kv-offload", NoKvOffload(cfg, m));
        Add(standard, "preset:load-mode", LoadMode(cfg, m));
        Add(standard, "preset:split-mode", SplitMode(cfg, m));
        Add(standard, "preset:main-gpu", MainGpu(cfg, m));
        Add(standard, "preset:tensor-split", TensorSplit(cfg, m));
        Add(standard, "preset:numa", Numa(cfg, m));
        Add(standard, "preset:device", Device(cfg, m));
        Add(standard, "preset:n-cpu-ffn", NCpuFfn(cfg, m));
        Add(standard, "preset:rope-scaling", RopeScaling(cfg, m));
        Add(standard, "preset:rope-scale", RopeScale(cfg, m));
        Add(standard, "preset:rope-freq-base", RopeFreqBase(cfg, m));
        Add(standard, "preset:rope-freq-scale", RopeFreqScale(cfg, m));
        Add(standard, "preset:yarn-orig-ctx", YarnOrigCtx(cfg, m));
        Add(standard, "preset:yarn-ext-factor", YarnExtFactor(cfg, m));
        Add(standard, "preset:yarn-attn-factor", YarnAttnFactor(cfg, m));
        Add(standard, "preset:yarn-beta-slow", YarnBetaSlow(cfg, m));
        Add(standard, "preset:yarn-beta-fast", YarnBetaFast(cfg, m));

        var kv = ParameterEngine.Resolve("preset:kv-unified", context);
        Add(standard, "preset:kv-unified",
            kv.ShouldWrite && kv.Value is not null ? (kv.Value == "on" ? "1" : "0") : null);

        Add(standard, "preset:seed", Seed(cfg, m));
        Add(standard, "preset:top-k", TopK(cfg, m));
        Add(standard, "preset:top-p", TopP(cfg, m));
        Add(standard, "preset:min-p", MinP(cfg, m));
        Add(standard, "preset:repeat-penalty", RepeatPenalty(cfg, m));
        Add(standard, "preset:presence-penalty", PresencePenalty(cfg, m));
        Add(standard, "preset:frequency-penalty", FrequencyPenalty(cfg, m));
        Add(standard, "preset:chat-template-file", ChatTemplate(cfg, m));
        Add(standard, "preset:reasoning", Reasoning(cfg, m));
        Add(standard, "preset:reasoning-format", ReasoningFormat(cfg, m));
        Add(standard, "preset:reasoning-budget", ReasoningBudget(cfg, m));
        Add(standard, "preset:batch-size", Batch(cfg, m));
        Add(standard, "preset:ubatch-size", UBatch(cfg, m));
        Add(standard, "preset:cache-type-k", CacheK(cfg, m));
        Add(standard, "preset:cache-type-v", CacheV(cfg, m));

        var flash = ParameterEngine.Resolve("preset:flash-attn", context);
        Add(standard, "preset:flash-attn", flash.ShouldWrite ? flash.Value : null);
        Add(standard, "preset:parallel", Parallel(m));

        var mainMoe = GgufInspector.InspectMoe(m.ModelPath);
        var moeCpuLayers = m.MoeCpuLayersOverride ?? cfg.MoeCpuLayers;
        var moeCacheMib = m.MoeCacheMibOverride ?? cfg.MoeCacheMib;
        var moeCacheShare = m.MoeCacheCpuShareOverride ?? cfg.MoeCacheCpuShare;
        if (mainMoe.IsMoe && moeCpuLayers is not null)
        {
            if (moeCpuLayers == 0)
                Add(standard, "preset:cpu-moe", "1");
            else if (moeCpuLayers > 0)
                Add(standard, "preset:n-cpu-moe", moeCpuLayers.Value.ToString(Inv));

            if (moeCacheMib is >= 0)
                Add(standard, "preset:moe-cache-mib", moeCacheMib.Value.ToString(Inv));
            if (moeCacheShare is >= 0)
                Add(standard, "preset:moe-cache-cpu-share", Num(moeCacheShare));
        }
        Add(standard, "preset:shard", Shard(m));

        var specTypes = SpecTypes(m);
        if (specTypes.Count == 0)
            return (standard, spec, "未启用");

        Add(spec, "preset:spec-type", string.Join(",", specTypes));
        var hasDraftContext = DraftSpecType(m).Length > 0 &&
                              specTypes.Contains(DraftSpecType(m), StringComparer.OrdinalIgnoreCase);

        if (hasDraftContext)
        {
            if (m.DraftNMaxOverrideSet && m.DraftNMaxOverride > 0)
                Add(spec, "preset:spec-draft-n-max", m.DraftNMaxOverride.ToString(Inv));
            if (m.DraftNMin is >= 0)
                Add(spec, "preset:spec-draft-n-min", m.DraftNMin.Value.ToString(Inv));
            if (m.DraftPMin is >= 0)
                Add(spec, "preset:spec-draft-p-min", Num(m.DraftPMin));
            if (m.DraftPSplit is >= 0)
                Add(spec, "preset:spec-draft-p-split", Num(m.DraftPSplit));
            Add(spec, "preset:spec-draft-sampling", m.DraftSampling);
            if (m.DraftThreads is > 0)
                Add(spec, "preset:spec-draft-threads", m.DraftThreads.Value.ToString(Inv));
            if (m.DraftThreadsBatch is > 0)
                Add(spec, "preset:spec-draft-threads-batch", m.DraftThreadsBatch.Value.ToString(Inv));
            Add(spec, "preset:spec-draft-device", m.DraftDevice);
            if (m.DraftBackendSampling is not null)
                Add(spec, "preset:spec-draft-backend-sampling", m.DraftBackendSampling.Value ? "1" : "0");

            var draftMoe = GgufInspector.DraftMoeAvailable(m.MtpMode, m.ModelPath, m.DraftModelPath);
            if (draftMoe && m.DraftMoeCpuLayers == 0)
                Add(spec, "preset:spec-draft-cpu-moe", "1");
            else if (draftMoe && m.DraftMoeCpuLayers is > 0)
                Add(spec, "preset:spec-draft-n-cpu-moe", m.DraftMoeCpuLayers.Value.ToString(Inv));

            var cacheK = CacheK(cfg, m);
            var cacheV = CacheV(cfg, m);
            var draftK = string.IsNullOrWhiteSpace(m.DraftCacheTypeK) ? cacheK : m.DraftCacheTypeK;
            var draftV = string.IsNullOrWhiteSpace(m.DraftCacheTypeV) ? cacheV : m.DraftCacheTypeV;
            Add(spec, "preset:spec-draft-type-k", draftK);
            Add(spec, "preset:spec-draft-type-v", draftV);

            var draftNgl = !string.IsNullOrWhiteSpace(m.DraftNglOverride)
                ? m.DraftNglOverride
                : NglValue(cfg, m);
            Add(spec, "preset:spec-draft-ngl", draftNgl);

            var mainUbatch = UBatch(cfg, m);
            var draftUbatch = m.SpecDraftNUbatchSet
                ? (m.SpecDraftNUbatch > 0 ? m.SpecDraftNUbatch.ToString(Inv) : null)
                : mainUbatch;
            Add(spec, "preset:spec-draft-n-ubatch", draftUbatch);

            if (NeedsDraftPath(m.MtpMode))
                Add(spec, "preset:model-draft",
                    m.DraftModelPath?.Replace('\\', '/'));
        }

        if (m.NgramTypes.Contains("ngram-mod", StringComparer.OrdinalIgnoreCase))
        {
            if (m.NgramModNMatch is > 0) Add(spec, "preset:spec-ngram-mod-n-match", m.NgramModNMatch.Value.ToString(Inv));
            if (m.NgramModNMin is > 0) Add(spec, "preset:spec-ngram-mod-n-min", m.NgramModNMin.Value.ToString(Inv));
            if (m.NgramModNMax is > 0) Add(spec, "preset:spec-ngram-mod-n-max", m.NgramModNMax.Value.ToString(Inv));
        }
        if (m.NgramTypes.Contains("ngram-simple", StringComparer.OrdinalIgnoreCase))
        {
            if (m.NgramSimpleSizeN is > 0) Add(spec, "preset:spec-ngram-simple-size-n", m.NgramSimpleSizeN.Value.ToString(Inv));
            if (m.NgramSimpleSizeM is > 0) Add(spec, "preset:spec-ngram-simple-size-m", m.NgramSimpleSizeM.Value.ToString(Inv));
            if (m.NgramSimpleMinHits is > 0) Add(spec, "preset:spec-ngram-simple-min-hits", m.NgramSimpleMinHits.Value.ToString(Inv));
        }
        if (m.NgramTypes.Contains("ngram-map-k", StringComparer.OrdinalIgnoreCase))
        {
            if (m.NgramMapKSizeN is > 0) Add(spec, "preset:spec-ngram-map-k-size-n", m.NgramMapKSizeN.Value.ToString(Inv));
            if (m.NgramMapKSizeM is > 0) Add(spec, "preset:spec-ngram-map-k-size-m", m.NgramMapKSizeM.Value.ToString(Inv));
            if (m.NgramMapKMinHits is > 0) Add(spec, "preset:spec-ngram-map-k-min-hits", m.NgramMapKMinHits.Value.ToString(Inv));
        }
        if (m.NgramTypes.Contains("ngram-map-k4v", StringComparer.OrdinalIgnoreCase))
        {
            if (m.NgramMapK4vSizeN is > 0) Add(spec, "preset:spec-ngram-map-k4v-size-n", m.NgramMapK4vSizeN.Value.ToString(Inv));
            if (m.NgramMapK4vSizeM is > 0) Add(spec, "preset:spec-ngram-map-k4v-size-m", m.NgramMapK4vSizeM.Value.ToString(Inv));
            if (m.NgramMapK4vMinHits is > 0) Add(spec, "preset:spec-ngram-map-k4v-min-hits", m.NgramMapK4vMinHits.Value.ToString(Inv));
        }

        return (standard, spec, SpecDesc(m, specTypes));
    }
}
