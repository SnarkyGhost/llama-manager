using System;
using System.Collections.Generic;
using System.Linq;

namespace LlamaManager.Services;

/// <summary>配置级 alias 完整性校验；router 依赖 alias 唯一性。</summary>
public static class AliasValidation
{
    public static string? Validate(AppConfig cfg)
    {
        var groups = cfg.Models
            .Where(m => !string.IsNullOrWhiteSpace(m.Alias))
            .GroupBy(m => m.Alias.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();
        if (groups.Count == 0) return null;

        return string.Join("；", groups.Select(g =>
            $"alias“{g.Key}”重复：{string.Join("、", g.Select(m => m.Name.Length > 0 ? m.Name : m.Id))}"));
    }
}
