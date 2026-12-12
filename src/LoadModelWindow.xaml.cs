using System.IO;
using System.Windows;
using System.Windows.Controls;
using LlamaManager.Services;
using MessageBox = System.Windows.MessageBox;

namespace LlamaManager;

public sealed class LoadModelItem
{
    public required ModelProfile Profile { get; init; }
    public string Name { get; init; } = "";
    public string ModelPath { get; init; } = "";
    public string? DraftModelPath { get; init; }
    public string StateText { get; init; } = "未加载";
    public bool IsSelected { get; set; }
}

public partial class LoadModelWindow : Window
{
    private readonly List<LoadModelItem> _items = new();

    public LoadModelWindow(AppConfig cfg, IReadOnlyList<string> loadedIds)
    {
        InitializeComponent();

        // 已停用的模型不参与加载：不出现在选择列表里
        foreach (var m in cfg.Models.Where(m => m.Enabled))
        {
            var item = new LoadModelItem
            {
                Profile = m,
                Name = m.Name,
                ModelPath = m.ModelPath,
                DraftModelPath = m.DraftModelPath,
                StateText = loadedIds.Contains(m.Id) ? "已加载" : "未加载"
            };
            item.IsSelected = cfg.SelectedModelId == m.Id;
            _items.Add(item);
        }

        ModelListBox.ItemsSource = _items;
    }

    /// <summary>确认后选中的模型 id。</summary>
    public string? SelectedModelId { get; private set; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0)
        {
            MessageBox.Show(this, "没有可加载的模型。已停用的模型不会出现在此列表，请先在「设置」页启用模型。", "加载模型",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var picked = _items.FirstOrDefault(i => i.IsSelected);
        if (picked is null)
        {
            MessageBox.Show(this, "请先选择一个模型。", "加载模型", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!File.Exists(picked.Profile.ModelPath))
        {
            MessageBox.Show(this, $"模型文件不存在：\n{picked.Profile.ModelPath}", "加载模型",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SelectedModelId = picked.Profile.Id;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
