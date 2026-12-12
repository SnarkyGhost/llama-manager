namespace LlamaManager.Services;

/// <summary>参数在关系图中的角色。</summary>
public enum ParamRole
{
    Active,
    Derived,
    Conditional,
    Constrained
}

/// <summary>参数求值上下文；Parallel 是本次求值使用的槽位值（UI 草稿或已保存值）。</summary>
public sealed record ParameterContext(
    AppConfig Config,
    ModelProfile Model,
    int? Parallel,
    bool? KvUnifiedOverride = null)
{
    public bool? KvUnified => KvUnifiedOverride ?? Model.KvUnifiedOverride;

    public string? CacheK => Model.CacheTypeKOverrideSet ? Model.CacheTypeKOverride : Config.KvCacheTypeK;
    public string? CacheV => Model.CacheTypeVOverrideSet ? Model.CacheTypeVOverride : Config.KvCacheTypeV;
    public string? DraftK => Model.DraftCacheTypeK;
    public string? DraftV => Model.DraftCacheTypeV;

    public bool HasQuantizedCache =>
        ConfigValidation.IsQuantizedCacheType(CacheK) ||
        ConfigValidation.IsQuantizedCacheType(CacheV) ||
        ConfigValidation.IsQuantizedCacheType(DraftK) ||
        ConfigValidation.IsQuantizedCacheType(DraftV);
}

/// <summary>
/// 参数关系规则。UI 可见性、默认值、隐藏清空、写入条件与派生值都从这里来。
/// </summary>
public sealed record ParameterRule(
    ParamRole Role,
    string[] DependsOn,
    Func<ParameterContext, bool> VisibleWhen,
    string? DefaultWhenVisible,
    bool ClearWhenHidden,
    Func<ParameterContext, bool> WriteWhen,
    Func<ParameterContext, string?>? Derive = null,
    Func<ParameterContext, string?>? Validate = null,
    Func<ParameterContext, string?>? CurrentValue = null,
    Func<ParameterContext, string?>? Reason = null);

/// <summary>一次参数求值的结果。</summary>
public sealed record ParameterResolution(
    string Key,
    ParamRole Role,
    bool Visible,
    string? Value,
    bool ShouldWrite,
    bool ShouldClear,
    string? Reason,
    string? Error);

/// <summary>
/// 参数关系执行器。所有条件/派生规则只在这里求值，UI 与 Router 共用。
/// </summary>
public static class ParameterEngine
{
    public static ParameterResolution Resolve(string key, ParameterContext context)
    {
        var definition = ParameterCatalog.FindByKey(key);
        var rule = definition?.Rule;
        if (rule is null)
            return new(key, ParamRole.Active, true, null, false, false, null, null);

        var error = rule.Validate?.Invoke(context);

        if (rule.Role == ParamRole.Derived || rule.Derive is not null)
        {
            var derived = rule.Derive?.Invoke(context);
            return new(key, rule.Role, false, derived, derived is not null, false,
                rule.Reason?.Invoke(context), error);
        }

        if (!rule.VisibleWhen(context))
        {
            return new(key, rule.Role, false, null, false, rule.ClearWhenHidden,
                rule.Reason?.Invoke(context), error);
        }

        var value = rule.CurrentValue?.Invoke(context) ?? rule.DefaultWhenVisible;
        var write = rule.WriteWhen(context) && !string.IsNullOrWhiteSpace(value);
        return new(key, rule.Role, true, value, write,
            false, rule.Reason?.Invoke(context), error);
    }
}

/// <summary>
/// 非阻断的组合提示：ctx-size 是总池，parallel/kv-unified 决定怎么分。
/// </summary>
public static class ParameterWarnings
{
    public static string? ParallelContext(int? parallel, string? kvUnified, int? ctxSize)
    {
        if (parallel is null or 1) return null;

        var pool = ctxSize is > 0 ? $"ctx-size={ctxSize}" : "ctx-size 未覆盖（按模型默认总池）";
        var unified = kvUnified == "on";

        if (parallel is > 1)
        {
            return unified
                ? $"{pool} 是所有槽共享的 KV 总池，不是每槽 N×ctx；并发请求总量超过池会失败。"
                : $"{pool} 是总上下文，不是每槽；parallel={parallel} 且 kv-unified=off 时，每槽约 ctx÷{parallel}（256 对齐）。";
        }

        if (parallel == 0 && !unified)
            return "parallel 为 auto 且 kv-unified=off：槽位由 llama.cpp 决定，每槽上下文按实际槽数分配，可能小于 ctx-size。";

        return null;
    }
}
