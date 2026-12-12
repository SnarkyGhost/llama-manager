using System.IO;
using System.Windows;
using System.Windows.Controls;
using LlamaManager.Services;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace LlamaManager;

public sealed class ProfileRow
{
    public ProfileEntry Entry { get; init; } = new();
    public ModelProfile Model { get; init; } = new();
    public bool IsActive { get; init; }
    public string Name => Entry.Name;
    public string ModelAlias => Model.Alias;
    public string AttributeText => Entry.AttributeText;
    public string AtText => Entry.AtText;
    public string Note => Entry.Note;
    public string ActiveText => IsActive ? "● active" : "";
}

public partial class ProfileWindow : Window
{
    private readonly AppConfig _cfg;
    private readonly Action? _onApplied;
    private readonly Func<bool>? _stopBeforeDeactivate;
    private readonly List<ModelProfile> _models;
    private List<ProfileRow> _rows = new();
    private bool _syncingModel;

    public ProfileWindow(AppConfig cfg, ModelProfile? active, Action? onApplied = null,
        Func<bool>? stopBeforeDeactivate = null)
    {
        InitializeComponent();

        _cfg = cfg;
        _onApplied = onApplied;
        _stopBeforeDeactivate = stopBeforeDeactivate;

        // 已禁用模型不应出现在 alias 下拉与聚合列表中。
        // 已禁用模型不进入常规下拉；但 active 中的模型必须保留，否则无法解除。
        _models = cfg.Models.Where(m => m.Enabled || m.IsProfileActive).ToList();
        _syncingModel = true;
        ModelCombo.ItemsSource = _models;
        ModelCombo.SelectedItem = active is not null && _models.Contains(active)
            ? active
            : _models.FirstOrDefault();
        _syncingModel = false;

        ModelCombo.SelectionChanged += (_, _) =>
        {
            if (_syncingModel) return;
            ProfileList.SelectedItem = null;
            NameBox.Text = "";
            NoteBox.Text = "";
            ProfileParamsBox.Text = "";
            RefreshRows();
            StatusText.Text = "选择档案可查看参数；保存会写入当前模型 alias。";
        };

        RefreshRows();
    }

    private ModelProfile? SelectedModel => ModelCombo.SelectedItem as ModelProfile;

    private static string RowKey(ProfileRow row) => row.Model.Id + "\u001f" + row.Entry.Name;

    private static void SyncActiveModel(ModelProfile model)
    {
        var state = ActiveProfileStore.Find(model.Id);
        if (ActiveProfileStore.LastError is not null) return;
        if (state is null)
        {
            model.ActiveParameters = null;
            model.ActiveProfileName = null;
            return;
        }
        if (!string.Equals(state.Alias, model.Alias, StringComparison.Ordinal))
        {
            state.Alias = model.Alias;
            ActiveProfileStore.Upsert(state);
        }
        model.ActiveParameters = new Dictionary<string, string>(state.Parameters);
        model.ActiveProfileName = state.ProfileName;
    }

    /// <summary>只显示当前 alias 对应的 Profile 页。</summary>
    private void RefreshRows()
    {
        var selectedKey = (ProfileList.SelectedItem as ProfileRow) is { } row ? RowKey(row) : null;
        var model = SelectedModel;
        if (model is null)
        {
            _rows = new List<ProfileRow>();
            ProfileList.ItemsSource = null;
            UpdateStatus();
            StatusText.Text = "没有可用的模型，请先在设置页添加模型。";
            return;
        }

        SyncActiveModel(model);
        var page = ParameterProfileStore.Load(model.Id, model.Alias);
        if (page.LoadError is not null)
        {
            _rows = new List<ProfileRow>();
            ProfileList.ItemsSource = null;
            ProfileList.SelectedItem = null;
            UpdateStatus();
            StatusText.Text = "档案读取失败：" + page.LoadError;
            return;
        }
        var entries = page.Profiles.ToList();

        // active 档案被删除时仍保留一条可解除的内存行。
        if (model.ActiveProfileName is { } activeName &&
            !entries.Any(p => string.Equals(p.Name, activeName, StringComparison.Ordinal)))
        {
            entries.Insert(0, new ProfileEntry
            {
                Name = activeName,
                Attribute = "A",
                At = DateTime.Now,
                Note = "档案文件已删除，当前 active 参数仅存在于恢复快照",
                Parameters = model.ActiveParameters is null
                    ? new Dictionary<string, string>()
                    : new Dictionary<string, string>(model.ActiveParameters)
            });
        }

        _rows = entries
            .OrderByDescending(p => p.At)
            .Select(p => new ProfileRow
            {
                Entry = p,
                Model = model,
                IsActive = string.Equals(model.ActiveProfileName, p.Name, StringComparison.Ordinal)
            })
            .ToList();

        ProfileList.ItemsSource = null;
        ProfileList.ItemsSource = _rows;
        ProfileList.SelectedItem = selectedKey is null
            ? null
            : _rows.FirstOrDefault(r => RowKey(r) == selectedKey);
        UpdateStatus();
    }

    private ProfileEntry? SelectedEntry => (ProfileList.SelectedItem as ProfileRow)?.Entry;

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        var row = ProfileList.SelectedItem as ProfileRow;
        var model = row?.Model ?? SelectedModel;
        if (model is null)
        {
            StatusText.Text = "请选择要保存配置的模型。";
            return;
        }

        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            StatusText.Text = "档案名不能为空。";
            return;
        }

        var page = ParameterProfileStore.Load(model.Id, model.Alias);
        if (page.LoadError is not null)
        {
            StatusText.Text = "保存失败：档案文件损坏，已保留原文件：" + page.LoadError;
            return;
        }
        // 档案名区分大小写；同名覆盖，不弹确认。
        var existing = page.Profiles.FirstOrDefault(p =>
            string.Equals(p.Name, name, StringComparison.Ordinal));
        var overwritten = existing is not null;
        var entry = ParameterProfileStore.Capture(_cfg, model, name, NoteBox.Text);

        if (existing is not null) page.Profiles.Remove(existing);
        page.Profiles.Insert(0, entry);
        page.Alias = model.Alias;
        try
        {
            ParameterProfileStore.Save(page);
        }
        catch (Exception ex)
        {
            StatusText.Text = "保存失败：" + ex.Message;
            return;
        }

        // active 档案被覆盖时，overlay 就是当前值；同步恢复快照。
        if (string.Equals(model.ActiveProfileName, name, StringComparison.Ordinal))
        {
            model.ActiveParameters = new Dictionary<string, string>(entry.Parameters);
            try
            {
                ActiveProfileStore.Upsert(new ActiveProfileState
                {
                    ModelId = model.Id,
                    Alias = model.Alias,
                    ProfileName = name,
                    Parameters = new Dictionary<string, string>(entry.Parameters)
                });
            }
            catch (Exception ex)
            {
                StatusText.Text = "档案已保存，但 active 恢复文件写入失败：" + ex.Message;
                return;
            }
            _onApplied?.Invoke();
        }

        RefreshRows();
        var selected = _rows.FirstOrDefault(r => r.Model.Id == model.Id &&
            string.Equals(r.Entry.Name, name, StringComparison.Ordinal));
        ProfileList.SelectedItem = selected;
        StatusText.Text = overwritten
            ? $"已覆盖“{name}”（{model.Alias}，属性 {entry.Attribute}）。"
            : $"已保存“{name}”（{model.Alias}，属性 {entry.Attribute}）。";
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not ProfileRow row)
        {
            StatusText.Text = "请先选中一个档案。";
            return;
        }

        if (row.IsActive)
        {
            if (!Deactivate(row.Model)) return;
            StatusText.Text = $"已解除“{row.Entry.Name}”（{row.Model.Alias}）。";
        }
        else
        {
            var oldParameters = row.Model.ActiveParameters;
            var oldName = row.Model.ActiveProfileName;
            row.Model.ActiveParameters = new Dictionary<string, string>(row.Entry.Parameters);
            row.Model.ActiveProfileName = row.Entry.Name;
            try
            {
                ActiveProfileStore.Upsert(new ActiveProfileState
                {
                    ModelId = row.Model.Id,
                    Alias = row.Model.Alias,
                    ProfileName = row.Entry.Name,
                    Parameters = new Dictionary<string, string>(row.Entry.Parameters)
                });
            }
            catch (Exception ex)
            {
                row.Model.ActiveParameters = oldParameters;
                row.Model.ActiveProfileName = oldName;
                RefreshRows();
                StatusText.Text = "应用失败：active 恢复文件写入失败：" + ex.Message;
                return;
            }
            _onApplied?.Invoke();
            RefreshRows();
            ProfileList.SelectedItem = _rows.FirstOrDefault(r =>
                r.Model.Id == row.Model.Id &&
                string.Equals(r.Entry.Name, row.Entry.Name, StringComparison.Ordinal));
            StatusText.Text = $"已应用“{row.Entry.Name}”（{row.Model.Alias}）：临时隔离全局模型参数。";
        }
    }

    private bool Deactivate(ModelProfile model)
    {
        if (_stopBeforeDeactivate is not null && !_stopBeforeDeactivate())
        {
            StatusText.Text = "解除失败：服务未能停止，active 状态已保留。";
            return false;
        }

        var oldParameters = model.ActiveParameters;
        var oldName = model.ActiveProfileName;
        model.ActiveParameters = null;
        model.ActiveProfileName = null;
        try
        {
            ActiveProfileStore.Remove(model.Id);
        }
        catch (Exception ex)
        {
            model.ActiveParameters = oldParameters;
            model.ActiveProfileName = oldName;
            StatusText.Text = "解除失败，active 状态已保留：" + ex.Message;
            return false;
        }

        _onApplied?.Invoke();
        RefreshRows();
        return true;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not ProfileRow row) return;

        var page = ParameterProfileStore.Load(row.Model.Id, row.Model.Alias);
        if (page.LoadError is not null)
        {
            StatusText.Text = "复制失败：档案文件损坏，已保留原文件：" + page.LoadError;
            return;
        }
        var baseName = row.Entry.Name + " 副本";
        var name = baseName;
        var n = 2;
        while (page.Profiles.Any(p => string.Equals(p.Name, name, StringComparison.Ordinal)))
            name = baseName + " " + n++;

        var copy = new ProfileEntry
        {
            Name = name,
            Attribute = row.Entry.Attribute,
            At = DateTime.Now,
            Note = row.Entry.Note,
            Parameters = new Dictionary<string, string>(row.Entry.Parameters)
        };
        page.Profiles.Insert(0, copy);
        try
        {
            ParameterProfileStore.Save(page);
        }
        catch (Exception ex)
        {
            StatusText.Text = "复制失败：" + ex.Message;
            return;
        }
        RefreshRows();
        ProfileList.SelectedItem = _rows.FirstOrDefault(r =>
            r.Model.Id == row.Model.Id && string.Equals(r.Entry.Name, name, StringComparison.Ordinal));
        StatusText.Text = $"已复制为“{name}”。";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not ProfileRow row) return;

        if (MessageBox.Show(this, $"删除档案“{row.Entry.Name}”（{row.Model.Alias}）？",
                "沙盒调参", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        if (row.IsActive && !Deactivate(row.Model)) return;

        var page = ParameterProfileStore.Load(row.Model.Id, row.Model.Alias);
        if (page.LoadError is not null)
        {
            StatusText.Text = "删除失败：档案文件损坏，已保留原文件：" + page.LoadError;
            return;
        }
        page.Profiles.RemoveAll(p => string.Equals(p.Name, row.Entry.Name, StringComparison.Ordinal));
        try
        {
            ParameterProfileStore.Save(page);
        }
        catch (Exception ex)
        {
            StatusText.Text = "删除失败：" + ex.Message;
            return;
        }
        RefreshRows();
        StatusText.Text = $"已删除“{row.Entry.Name}”。";
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "导入沙盒调参页",
            Filter = "沙盒调参|*.json|所有文件|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var imported = ParameterProfileStore.Import(dlg.FileName);
            var target = _cfg.Models.FirstOrDefault(m => m.Id == imported.ModelId && m.Enabled);
            if (target is null)
            {
                StatusText.Text = "导入失败：档案的 modelId 不存在或模型已禁用。";
                return;
            }
            if (!string.Equals(target.Alias, imported.Alias, StringComparison.Ordinal))
            {
                StatusText.Text = "导入失败：档案的 alias 与当前模型不匹配。";
                return;
            }

            var page = ParameterProfileStore.Load(target.Id, target.Alias);
            if (page.LoadError is not null)
            {
                StatusText.Text = "导入失败：目标档案文件损坏，已保留原文件：" + page.LoadError;
                return;
            }
            var added = 0;
            var overwritten = 0;
            foreach (var entry in imported.Profiles)
            {
                var old = page.Profiles.FirstOrDefault(p =>
                    string.Equals(p.Name, entry.Name, StringComparison.Ordinal));
                if (old is not null)
                {
                    page.Profiles.Remove(old);
                    overwritten++;
                }
                else
                {
                    added++;
                }
                page.Profiles.Add(entry);
            }
            page.Alias = target.Alias;
            ParameterProfileStore.Save(page);
            _syncingModel = true;
            ModelCombo.SelectedItem = target;
            _syncingModel = false;
            RefreshRows();
            StatusText.Text = $"导入完成：新增 {added}，覆盖 {overwritten}；导入档案均为 deactive。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "导入失败：" + ex.Message;
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var model = (ProfileList.SelectedItem as ProfileRow)?.Model ?? SelectedModel;
        if (model is null)
        {
            StatusText.Text = "请选择要导出的模型。";
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "导出沙盒调参页",
            Filter = "沙盒调参|*.json|所有文件|*.*",
            FileName = $"profile-{model.Alias}-{model.Id}.json".Replace(':', '_')
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var page = ParameterProfileStore.Load(model.Id, model.Alias);
            if (page.LoadError is not null)
            {
                StatusText.Text = "导出失败：档案文件损坏，已保留原文件：" + page.LoadError;
                return;
            }
            ParameterProfileStore.Export(dlg.FileName, page);
            StatusText.Text = $"已导出 {model.Alias} 的全部 {page.Profiles.Count} 个档案。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "导出失败：" + ex.Message;
        }
    }

    private void ProfileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfileList.SelectedItem is ProfileRow row)
        {
            _syncingModel = true;
            ModelCombo.SelectedItem = row.Model;
            _syncingModel = false;
            NameBox.Text = row.Entry.Name;
            NoteBox.Text = row.Entry.Note;
            ProfileParamsBox.Text = row.Entry.Parameters.Count == 0
                ? "（该档案没有保存模型级参数）"
                : string.Join(Environment.NewLine,
                    row.Entry.Parameters.Select(kv => $"{kv.Key} = {kv.Value}"));
        }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var row = ProfileList.SelectedItem as ProfileRow;
        var active = row?.IsActive == true;
        ApplyButton.IsEnabled = row is not null;
        ApplyButton.Content = active ? "解除" : "应用";
        ApplyButton.Background = (System.Windows.Media.Brush)FindResource(
            active ? "PressedBrush" : "AccentBrush");
        ApplyButton.Foreground = (System.Windows.Media.Brush)FindResource(
            active ? "TextBrush" : "AccentTextBrush");
        ApplyButton.BorderBrush = (System.Windows.Media.Brush)FindResource(
            active ? "LineBrush" : "AccentBrush");
        if (row is not null)
            StatusText.Text = $"{row.Entry.Name} · {row.Model.Alias} · 属性 {row.Entry.AttributeText} · {row.Entry.AtText}";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
