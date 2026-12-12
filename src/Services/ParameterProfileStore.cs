using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlamaManager.Services;

/// <summary>一个模型页下的单个参数档案。只保存模型级参数，不保存 model/alias。</summary>
public sealed class ProfileEntry
{
    public string Name { get; set; } = "";
    /// <summary>A = active 态保存；D = deactive 态保存。</summary>
    public string Attribute { get; set; } = "D";
    public DateTime At { get; set; } = DateTime.Now;
    public string Note { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = new();

    [JsonIgnore] public string AtText => At.ToString("MM-dd HH:mm:ss");
    [JsonIgnore] public string AttributeText => Attribute == "A" ? "A" : "D";
}

/// <summary>一个模型页对应的 profile 文件：ModelId + Alias + 全部档案。</summary>
public sealed class ProfilePage
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string ModelId { get; set; } = "";
    public string Alias { get; set; } = "";
    public List<ProfileEntry> Profiles { get; set; } = new();

    [JsonIgnore] public string? LoadError { get; set; }
}

/// <summary>active-profiles.json 的带版本文件封装。</summary>
public sealed class ActiveProfileFile
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public List<ActiveProfileState> States { get; set; } = new();
}

/// <summary>active Profile 的临时覆盖层，持久化用于崩溃恢复。</summary>
public sealed class ActiveProfileState
{
    public string ModelId { get; set; } = "";
    public string Alias { get; set; } = "";
    public string ProfileName { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = new();
}

public static class ParameterProfileStore
{
    public static string RootDirectory { get; } = Path.Combine(ConfigService.ConfigDirectory, "profiles");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string PathFor(string modelId)
    {
        var safe = new string(modelId.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
        if (safe.Length == 0) safe = "model";
        return Path.Combine(RootDirectory, safe + ".json");
    }

    public static ProfilePage Load(string modelId, string alias)
    {
        var path = PathFor(modelId);
        if (!File.Exists(path)) return new ProfilePage { ModelId = modelId, Alias = alias };
        try
        {
            var page = JsonSerializer.Deserialize<ProfilePage>(File.ReadAllText(path), JsonOptions)
                       ?? new ProfilePage();
            if (page.SchemaVersion > ProfilePage.CurrentSchemaVersion)
            {
                PreserveCorrupt(path);
                return new ProfilePage
                {
                    ModelId = modelId,
                    Alias = alias,
                    LoadError = $"Profile 的 schemaVersion={page.SchemaVersion} 高于当前支持的 {ProfilePage.CurrentSchemaVersion}"
                };
            }
            page.SchemaVersion = ProfilePage.CurrentSchemaVersion;
            page.ModelId = modelId;
            page.Alias = alias;
            page.Profiles ??= new List<ProfileEntry>();
            return page;
        }
        catch (Exception ex)
        {
            PreserveCorrupt(path);
            return new ProfilePage
            {
                ModelId = modelId,
                Alias = alias,
                LoadError = "Profile 读取失败：" + ex.Message
            };
        }
    }

    private static void PreserveCorrupt(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Copy(path, path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), false);
        }
        catch { }
    }

    public static void Save(ProfilePage page)
    {
        if (page.LoadError is not null) return;
        page.SchemaVersion = ProfilePage.CurrentSchemaVersion;
        Directory.CreateDirectory(RootDirectory);
        AtomicFile.WriteAllText(PathFor(page.ModelId), JsonSerializer.Serialize(page, JsonOptions));
    }

    public static void Export(string file, ProfilePage page)
        => File.WriteAllText(file, JsonSerializer.Serialize(page, JsonOptions));

    public static ProfilePage Import(string file)
    {
        var page = JsonSerializer.Deserialize<ProfilePage>(File.ReadAllText(file), JsonOptions)
                   ?? throw new InvalidDataException("档案文件为空");
        page.Profiles ??= new List<ProfileEntry>();
        if (page.SchemaVersion > ProfilePage.CurrentSchemaVersion)
            throw new InvalidDataException($"档案 schemaVersion={page.SchemaVersion} 高于当前支持的 {ProfilePage.CurrentSchemaVersion}");
        page.SchemaVersion = ProfilePage.CurrentSchemaVersion;
        if (string.IsNullOrWhiteSpace(page.ModelId))
            throw new InvalidDataException("档案缺少 modelId");
        if (string.IsNullOrWhiteSpace(page.Alias))
            throw new InvalidDataException("档案缺少 alias");
        return page;
    }

    public static void MigrateAlias(string modelId, string alias)
    {
        var page = Load(modelId, alias);
        if (page.LoadError is not null) return;
        page.Alias = alias;
        Save(page);
    }

    public static void DeleteModelFile(string modelId)
    {
        var path = PathFor(modelId);
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>取当前实际会写进 preset 的模型级参数；active 时直接取隔离层。</summary>
    public static Dictionary<string, string> CaptureEffective(AppConfig cfg, ModelProfile model)
    {
        if (model.IsProfileActive)
        {
            var active = model.ActiveParameters is null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string>(model.ActiveParameters);
            active.Remove("flash-attn");
            return active;
        }

        var section = RouterService.BuildModelSection(cfg, model, out _);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in section.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('[')) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (key.Equals("model", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("alias", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("flash-attn", StringComparison.OrdinalIgnoreCase))
                continue;
            result[key] = value;
        }
        return result;
    }

    public static ProfileEntry Capture(AppConfig cfg, ModelProfile model, string name, string note)
    {
        var parameters = CaptureEffective(cfg, model);
        return new ProfileEntry
        {
            Name = name.Trim(),
            Attribute = model.IsProfileActive ? "A" : "D",
            At = DateTime.Now,
            Note = note.Trim(),
            Parameters = parameters
        };
    }
}

public static class ActiveProfileStore
{
    public static string Path { get; } = System.IO.Path.Combine(ConfigService.ConfigDirectory, "active-profiles.json");
    public static string? LastError { get; private set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static List<ActiveProfileState> Load()
    {
        LastError = null;
        try
        {
            if (!File.Exists(Path)) return new List<ActiveProfileState>();
            var json = File.ReadAllText(Path);
            ActiveProfileFile? file = null;
            try
            {
                file = JsonSerializer.Deserialize<ActiveProfileFile>(json, JsonOptions);
            }
            catch
            {
                // 兼容旧版裸数组格式。
                var legacy = JsonSerializer.Deserialize<List<ActiveProfileState>>(json, JsonOptions);
                if (legacy is not null)
                    file = new ActiveProfileFile { States = legacy };
            }

            if (file is null)
            {
                LastError = "active-profiles.json 解析失败";
                PreserveCorrupt();
                return new List<ActiveProfileState>();
            }
            if (file.SchemaVersion > ActiveProfileFile.CurrentSchemaVersion)
            {
                LastError = $"active-profiles.json 的 schemaVersion={file.SchemaVersion} 高于当前支持的 {ActiveProfileFile.CurrentSchemaVersion}";
                PreserveCorrupt();
                return new List<ActiveProfileState>();
            }
            return file.States ?? new List<ActiveProfileState>();
        }
        catch (Exception ex)
        {
            LastError = "active-profiles.json 读取失败：" + ex.Message;
            PreserveCorrupt();
            return new List<ActiveProfileState>();
        }
    }

    private static void PreserveCorrupt()
    {
        try
        {
            if (File.Exists(Path))
                File.Copy(Path, Path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), false);
        }
        catch { }
    }

    public static void Save(IEnumerable<ActiveProfileState> states)
    {
        var list = states.ToList();
        if (list.Count == 0)
        {
            Clear();
            return;
        }
        Directory.CreateDirectory(ConfigService.ConfigDirectory);
        var file = new ActiveProfileFile
        {
            SchemaVersion = ActiveProfileFile.CurrentSchemaVersion,
            States = list
        };
        AtomicFile.WriteAllText(Path, JsonSerializer.Serialize(file, JsonOptions));
    }

    public static void Upsert(ActiveProfileState state)
    {
        var list = Load();
        if (LastError is not null)
            throw new InvalidOperationException("active 状态文件损坏，拒绝覆盖：" + LastError);
        list.RemoveAll(x => x.ModelId == state.ModelId);
        list.Add(state);
        Save(list);
    }

    public static void Remove(string modelId)
    {
        var list = Load();
        if (LastError is not null)
            throw new InvalidOperationException("active 状态文件损坏，拒绝修改：" + LastError);
        list.RemoveAll(x => x.ModelId == modelId);
        Save(list);
    }

    public static void Clear()
    {
        if (File.Exists(Path)) File.Delete(Path);
    }

    public static ActiveProfileState? Find(string modelId)
        => Load().FirstOrDefault(x => x.ModelId == modelId);
}
