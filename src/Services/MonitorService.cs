using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace LlamaManager.Services;

public sealed class ModelRuntimeStats
{
    public string ModelId { get; set; } = "";
    public string Alias { get; set; } = "";
    public bool Reachable { get; set; }
    public int ContextSize { get; set; }
    public int ContextUsed { get; set; }
    public int CacheTokens { get; set; }
    public int SlotsRunning { get; set; }
    public int SlotsTotal { get; set; } = 1;
    public bool Speculative { get; set; }
    public double? DecodeTps { get; set; }
    public double? PromptTps { get; set; }
    public long PromptTokensTotal { get; set; }
    public long GenTokensTotal { get; set; }
    public double? SpecDraftTokens { get; set; }
    public double? SpecAcceptedTokens { get; set; }
    public double? SpecAcceptRate { get; set; }
    public int RequestsProcessing { get; set; }
    public int RequestsDeferred { get; set; }
}

public sealed class MonitorService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>router 模式下 metrics/slots 需要带上 ?model= 指定实例。</summary>
    public async Task<ModelRuntimeStats> QueryAsync(int port, string apiKey, string modelId, string alias)
    {
        var stats = new ModelRuntimeStats { ModelId = modelId, Alias = alias };
        var suffix = string.IsNullOrEmpty(modelId) ? "" : $"?model={modelId}";

        var metrics = await GetTextAsync(port, apiKey, "metrics" + suffix);
        if (metrics is not null)
        {
            stats.Reachable = true;
            stats.DecodeTps = Metric(metrics, "llamacpp:predicted_tokens_seconds");
            stats.PromptTps = Metric(metrics, "llamacpp:prompt_tokens_seconds");
            stats.PromptTokensTotal = (long)(Metric(metrics, "llamacpp:prompt_tokens_total") ?? 0);
            stats.GenTokensTotal = (long)(Metric(metrics, "llamacpp:tokens_predicted_total") ?? 0);
            stats.RequestsProcessing = (int)(Metric(metrics, "llamacpp:requests_processing") ?? 0);
            stats.RequestsDeferred = (int)(Metric(metrics, "llamacpp:requests_deferred") ?? 0);

            var draft = Metric(metrics, "llamacpp:spec_decode_num_draft_tokens_total");
            var accepted = Metric(metrics, "llamacpp:spec_decode_num_accepted_tokens_total");
            if (draft.HasValue) stats.SpecDraftTokens = draft;
            if (accepted.HasValue) stats.SpecAcceptedTokens = accepted;
            if (draft is > 0 && accepted.HasValue)
                stats.SpecAcceptRate = Math.Round(accepted.Value / draft.Value * 100, 1);
        }

        var slots = await GetJsonAsync(port, apiKey, "slots" + suffix);
        if (slots is { ValueKind: JsonValueKind.Array })
        {
            var arr = slots.Value;
            stats.SlotsTotal = Math.Max(1, arr.GetArrayLength());
            foreach (var slot in arr.EnumerateArray())
            {
                if (slot.TryGetProperty("n_ctx", out var nc) && nc.TryGetInt32(out var nctx))
                    stats.ContextSize = Math.Max(stats.ContextSize, nctx);
                if (slot.TryGetProperty("n_past", out var np) && np.TryGetInt32(out var npast))
                    stats.ContextUsed = Math.Max(stats.ContextUsed, npast);
                if (slot.TryGetProperty("cache_tokens", out var ct) && ct.TryGetInt32(out var ctt))
                    stats.CacheTokens = Math.Max(stats.CacheTokens, ctt);
                if (slot.TryGetProperty("speculative", out var sp) && sp.ValueKind == JsonValueKind.True)
                    stats.Speculative = true;
                if (slot.TryGetProperty("is_processing", out var ip) && ip.ValueKind == JsonValueKind.True)
                    stats.SlotsRunning++;
            }
        }

        return stats;
    }

    private async Task<string?> GetTextAsync(int port, string apiKey, string path)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/{path}");
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            using var resp = await _http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsStringAsync();
        }
        catch { return null; }
    }

    private async Task<JsonElement?> GetJsonAsync(int port, string apiKey, string path)
    {
        var text = await GetTextAsync(port, apiKey, path);
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch { return null; }
    }

    private static double? Metric(string text, string name)
    {
        foreach (var line in text.Split('\n'))
        {
            if (!line.StartsWith(name, StringComparison.Ordinal)) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                return v;
        }
        return null;
    }

    public void Dispose() => _http.Dispose();
}
