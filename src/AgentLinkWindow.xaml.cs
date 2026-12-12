using System.Windows;
using LlamaManager.Services;

namespace LlamaManager;

/// <summary>
/// Agent 接入信息窗口。
/// 只展示三项可复制的 OpenAI 兼容接入信息；不代启动任何外部程序。
/// </summary>
public partial class AgentLinkWindow : Window
{
    private readonly AppConfig _cfg;

    public AgentLinkWindow(AppConfig cfg, ModelProfile? active)
    {
        InitializeComponent();

        _cfg = cfg;

        BaseUrlBox.Text = AgentService.BuildBaseUrl(cfg);
        ApiKeyBox.Text = cfg.ApiKey;
        ModelBox.Text = EffectiveModel(active, cfg);

        if (active is not null)
            SubtitleText.Text = $"将模型 {active.Alias} 通过标准 OpenAI 兼容接口提供给任意 Agent 使用。";
    }

    /// <summary>模型名跟随当前选中的模型；没有选中时沿用配置里已记录的模型名。</summary>
    private static string EffectiveModel(ModelProfile? active, AppConfig cfg)
    {
        if (active is null) return cfg.Agent.Model;
        if (!string.IsNullOrWhiteSpace(active.Alias)) return active.Alias;
        return active.Id;
    }

    public bool Saved { get; private set; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        _cfg.Agent.ApiKey = ApiKeyBox.Text.Trim();
        _cfg.Agent.Model = ModelBox.Text.Trim();

        Saved = true;
        DialogResult = true;
        Close();
    }
}
