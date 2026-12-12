namespace LlamaManager.Services;

/// <summary>
/// 与外部 Agent 联动。
/// 本程序只对外提供标准 OpenAI 兼容接入信息（Base URL / API Key / 模型名），
/// 任何能配置 OpenAI 兼容端点的工具都能使用；
/// 不绑定、不代写任何特定产品的配置文件。
/// </summary>
public sealed class AgentService
{
    private readonly AppConfig _cfg;

    public AgentService(AppConfig cfg) => _cfg = cfg;

    /// <summary>OpenAI 兼容端点的固定路径。</summary>
    public const string ChatCompletionsPath = "/v1/chat/completions";

    /// <summary>
    /// 实际生效的 Base URL：始终由设置页当前的 Host/Port 推导，
    /// 只保留固定的 /v1/chat/completions 后缀；端口更改后立即生效。
    /// </summary>
    public static string BuildBaseUrl(AppConfig cfg)
    {
        var host = string.IsNullOrWhiteSpace(cfg.Host) ? "<IP>" : cfg.Host.Trim().TrimEnd('/');
        var port = cfg.Port > 0 ? cfg.Port.ToString() : "<端口>";
        return $"http://{host}:{port}{ChatCompletionsPath}";
    }

    public string EffectiveBaseUrl => BuildBaseUrl(_cfg);

    /// <summary>
    /// 实际生效的 API Key：用户未填写时继承主配置的 ApiKey，
    /// 否则服务端要求鉴权而客户端不带，必然 401。
    /// </summary>
    public string EffectiveApiKey =>
        string.IsNullOrWhiteSpace(_cfg.Agent.ApiKey) ? _cfg.ApiKey : _cfg.Agent.ApiKey;

    /// <summary>实际生效的模型名：用户未指定时取当前激活模型别名。</summary>
    public string EffectiveModel(ModelProfile? active)
    {
        if (!string.IsNullOrWhiteSpace(_cfg.Agent.Model))
            return _cfg.Agent.Model;
        return active?.Alias ?? active?.Id ?? "";
    }

    /// <summary>
    /// 生成接入信息（通用，任何 OpenAI 兼容客户端都能用）。
    /// </summary>
    public string BuildConnectionInfo(ModelProfile? active)
    {
        var model = EffectiveModel(active);
        return
$@"接入信息（OpenAI 兼容接口）
Base URL : {EffectiveBaseUrl}
API Key  : {EffectiveApiKey}
模型     : {model}

把以上三项填入你的 Agent / 客户端的 OpenAI 兼容配置即可。
本程序只提供本地模型推理服务，不写入任何第三方配置文件。";
    }

    /// <summary>
    /// 建立接入：只记录接入信息并落盘到本程序自身配置，
    /// 不碰任何外部文件，也不要求本地装有某个特定 CLI。
    /// </summary>
    public async Task<(bool Ok, string Message)> LinkAsync(ModelProfile? active)
    {
        await Task.CompletedTask; // 保持异步签名，便于界面调用

        if (string.IsNullOrWhiteSpace(EffectiveModel(active)))
            return (false, "尚未选择模型，无法生成接入信息");

        _cfg.Agent.Linked = true;
        _cfg.Agent.Model = EffectiveModel(active);
        ConfigService.Save(_cfg);
        return (true, "接入信息已就绪：" + EffectiveBaseUrl);
    }

}
