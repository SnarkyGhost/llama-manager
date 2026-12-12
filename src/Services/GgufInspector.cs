using System.IO;
using System.Text;

namespace LlamaManager.Services;

/// <summary>MTP 判定证据等级。</summary>
public enum MtpEvidence
{
    None,
    HeaderHint,
    TensorNames
}

/// <summary>DFlash2 判定证据等级。</summary>
public enum DFlash2Evidence
{
    None,
    Metadata
}

/// <summary>草稿 GGUF 的投机解码能力。</summary>
public sealed record DraftCapabilities(
    string Architecture,
    bool IsDFlashArch,
    bool HasMtpTensor,
    bool HasMarkovHead,
    bool HasConfidenceHead,
    bool HasDflashSelector,
    bool HasLilicorrCandidate,
    bool HasEagle3Tensor,
    bool HasD2t)
{
    public static readonly DraftCapabilities Empty = new(
        "", false, false, false, false, false, false, false, false);
}

/// <summary>主模型是否为 MoE，以及专家规模。</summary>
public sealed record MoeInfo(
    bool IsMoe,
    int ExpertCount,
    int ExpertUsedCount,
    int ExpertSharedCount)
{
    public static readonly MoeInfo Empty = new(false, 0, 0, 0);

    public string Summary => !IsMoe
        ? "DENSE"
        : ExpertCount > 0
            ? $"MOE · {ExpertCount} 专家" +
              (ExpertUsedCount > 0 ? $" / 每 token {ExpertUsedCount}" : "") +
              (ExpertSharedCount > 0 ? $" + {ExpertSharedCount} 共享" : "")
            : "MOE";
}

/// <summary>
/// GGUF 轻量检查器：按 GGUF 结构解析 KV 与张量名表，不加载模型权重。
/// 结果按文件大小 + 修改时间缓存；同一文件只解析一次。
/// </summary>
public static class GgufInspector
{
    private const ulong MaxMetadataString = 8UL * 1024 * 1024;
    private const ulong MaxTensorNameLength = 4096;
    private const ulong MaxTensorCount = 1_000_000;
    private const ulong MaxKvCount = 100_000;
    private const ulong MaxArrayCount = 5_000_000;

    private static readonly Dictionary<string,
        (long Length, DateTime Mtime, MtpEvidence Mtp, DFlash2Evidence DFlash2,
         DraftCapabilities Caps, MoeInfo Moe)> Cache = new();
    private static readonly object Lock = new();

    public static bool HasMtpHead(string path) => InspectMtp(path) == MtpEvidence.TensorNames;

    public static MtpEvidence InspectMtp(string path)
    {
        if (!TryGetCached(path, out var hit)) return MtpEvidence.None;
        if (hit.Cached) return hit.Result.Mtp;
        var result = ScanGguf(path!);
        Store(path!, result);
        return result.Mtp;
    }

    public static DFlash2Evidence InspectDFlash2(string path)
    {
        if (!TryGetCached(path, out var hit)) return DFlash2Evidence.None;
        if (hit.Cached) return hit.Result.DFlash2;
        var result = ScanGguf(path!);
        Store(path!, result);
        return result.DFlash2;
    }

    public static DraftCapabilities InspectDraft(string path)
    {
        if (!TryGetCached(path, out var hit)) return DraftCapabilities.Empty;
        if (hit.Cached) return hit.Result.Caps;
        var result = ScanGguf(path!);
        Store(path!, result);
        return result.Caps;
    }

    public static MoeInfo InspectMoe(string path)
    {
        if (!TryGetCached(path, out var hit)) return MoeInfo.Empty;
        if (hit.Cached) return hit.Result.Moe;
        var result = ScanGguf(path!);
        Store(path!, result);
        return result.Moe;
    }

    /// <summary>
    /// Draft MOE 是否适用：内嵌 MTP 看主模型，外挂草稿看草稿 GGUF。
    /// 该判断同时用于界面隐藏和 preset 写入，避免两套逻辑。
    /// </summary>
    public static bool DraftMoeAvailable(MtpMode mode, string mainPath, string? draftPath)
    {
        if (mode == MtpMode.None) return false;
        if (mode == MtpMode.Embedded) return InspectMoe(mainPath).IsMoe;
        if (string.IsNullOrWhiteSpace(draftPath) || !File.Exists(draftPath)) return false;
        return InspectMoe(draftPath).IsMoe;
    }

    private static bool TryGetCached(string path,
        out (bool Cached, (MtpEvidence Mtp, DFlash2Evidence DFlash2, DraftCapabilities Caps,
            MoeInfo Moe) Result) hit)
    {
        hit = (false, (MtpEvidence.None, DFlash2Evidence.None, DraftCapabilities.Empty, MoeInfo.Empty));
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;

        var full = Path.GetFullPath(path);
        var fi = new FileInfo(full);
        lock (Lock)
        {
            if (Cache.TryGetValue(full, out var cached) &&
                cached.Length == fi.Length && cached.Mtime == fi.LastWriteTime)
            {
                hit = (true, (cached.Mtp, cached.DFlash2, cached.Caps, cached.Moe));
            }
        }
        return true;
    }

    private static void Store(string path,
        (MtpEvidence Mtp, DFlash2Evidence DFlash2, DraftCapabilities Caps, MoeInfo Moe) result)
    {
        var full = Path.GetFullPath(path);
        var fi = new FileInfo(full);
        lock (Lock)
        {
            Cache[full] = (fi.Length, fi.LastWriteTime, result.Mtp, result.DFlash2, result.Caps, result.Moe);
        }
    }

    private static (MtpEvidence Mtp, DFlash2Evidence DFlash2, DraftCapabilities Caps, MoeInfo Moe) ScanGguf(string path)
    {
        var none = (MtpEvidence.None, DFlash2Evidence.None, DraftCapabilities.Empty, MoeInfo.Empty);
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                64 * 1024, FileOptions.SequentialScan);
            using var br = new BinaryReader(fs, new UTF8Encoding(false), leaveOpen: false);

            var magic = br.ReadBytes(4);
            if (magic.Length != 4 || magic[0] != (byte)'G' || magic[1] != (byte)'G' ||
                magic[2] != (byte)'U' || magic[3] != (byte)'F')
                return none;

            var version = br.ReadUInt32();
            if (version is < 2 or > 3) return none;

            var tensorCount = br.ReadUInt64();
            var kvCount = br.ReadUInt64();
            if (tensorCount > MaxTensorCount || kvCount > MaxKvCount) return none;

            var architecture = "";
            var mtpHeader = false;
            var dflashSelector = false;
            var lilicorrCandidate = false;
            var confidenceHeader = false;
            var dflashBlock = false;
            var expertCount = 0;
            var expertUsed = 0;
            var expertShared = 0;

            for (ulong i = 0; i < kvCount; i++)
            {
                var key = ReadString(br, MaxMetadataString);
                var valueType = br.ReadUInt32();

                if (key.EndsWith(".expert_count", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadInteger(br, valueType, out var v))
                        expertCount = (int)Math.Clamp(v, 0, int.MaxValue);
                    else
                        ReadValue(br, valueType, key, 0, false, false);
                    continue;
                }

                if (key.EndsWith(".expert_used_count", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadInteger(br, valueType, out var v))
                        expertUsed = (int)Math.Clamp(v, 0, int.MaxValue);
                    else
                        ReadValue(br, valueType, key, 0, false, false);
                    continue;
                }

                if (key.EndsWith(".expert_shared_count", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadInteger(br, valueType, out var v))
                        expertShared = (int)Math.Clamp(v, 0, int.MaxValue);
                    else
                        ReadValue(br, valueType, key, 0, false, false);
                    continue;
                }

                if (key == "general.architecture" && valueType == 8)
                {
                    architecture = ReadString(br, MaxMetadataString);
                    continue;
                }

                if (key.Equals("lilicorr.candidate_topk", StringComparison.OrdinalIgnoreCase))
                {
                    var hit = ReadValue(br, valueType, key, 0, false, true);
                    lilicorrCandidate |= hit.DFlash2;
                    continue;
                }

                if (key.Equals("dflash.has_confidence_head", StringComparison.OrdinalIgnoreCase))
                {
                    var hit = ReadValue(br, valueType, key, 0, false, true);
                    confidenceHeader |= hit.DFlash2;
                    continue;
                }

                if (key.Equals("dflash.block_size", StringComparison.OrdinalIgnoreCase))
                {
                    var hit = ReadValue(br, valueType, key, 0, false, true);
                    dflashBlock |= hit.DFlash2;
                    continue;
                }

                var hints = ReadValue(br, valueType, key, 0,
                    IsMtpMetadataKey(key), IsDFlash2MetadataKey(key));
                mtpHeader |= hints.Mtp;
                dflashSelector |= hints.DFlash2;
            }

            var hasMtpTensor = false;
            var hasMarkov = false;
            var hasConfidenceTensor = false;
            var hasSelectorTensor = false;
            var hasLilicorrTensor = false;
            var hasEagleTensor = false;
            var hasD2t = false;
            var hasExpertTensor = false;

            for (ulong i = 0; i < tensorCount; i++)
            {
                var name = ReadString(br, MaxTensorNameLength);
                if (IsMtpTensorName(name)) hasMtpTensor = true;
                if (name.Equals("markov_w1.weight", StringComparison.OrdinalIgnoreCase)) hasMarkov = true;
                if (name.Equals("conf_proj.weight", StringComparison.OrdinalIgnoreCase)) hasConfidenceTensor = true;
                if (name.Equals("selector_hidden.weight", StringComparison.OrdinalIgnoreCase)) hasSelectorTensor = true;
                if (name.StartsWith("lilicorr.", StringComparison.OrdinalIgnoreCase)) hasLilicorrTensor = true;
                if (name.Contains("eagle", StringComparison.OrdinalIgnoreCase)) hasEagleTensor = true;
                if (name.Equals("d2t", StringComparison.OrdinalIgnoreCase)) hasD2t = true;
                if (name.Contains("ffn_gate_exps", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("ffn_up_exps", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("ffn_down_exps", StringComparison.OrdinalIgnoreCase))
                    hasExpertTensor = true;

                var dimensions = br.ReadUInt32();
                if (dimensions > 8) throw new InvalidDataException("GGUF 张量维度异常");
                SkipBytes(br, (long)dimensions * 8 + 4 + 8);
            }

            var isDFlash = architecture.Equals("dflash", StringComparison.OrdinalIgnoreCase);
            var selection = dflashSelector || hasSelectorTensor;
            var lilicorr = lilicorrCandidate || hasLilicorrTensor;
            var confidence = confidenceHeader || hasConfidenceTensor;
            var caps = new DraftCapabilities(
                architecture,
                isDFlash,
                hasMtpTensor,
                hasMarkov,
                confidence,
                selection,
                lilicorr,
                hasEagleTensor,
                hasD2t);

            var mtp = hasMtpTensor ? MtpEvidence.TensorNames
                : mtpHeader ? MtpEvidence.HeaderHint : MtpEvidence.None;
            var moe = new MoeInfo(expertCount > 1 || hasExpertTensor,
                expertCount, expertUsed, expertShared);
            return (mtp, selection ? DFlash2Evidence.Metadata : DFlash2Evidence.None, caps, moe);
        }
        catch
        {
            return none;
        }
    }

    private static bool TryReadInteger(BinaryReader br, uint valueType, out long value)
    {
        switch (valueType)
        {
            case 0: value = br.ReadByte(); return true;
            case 1: value = br.ReadSByte(); return true;
            case 2: value = br.ReadUInt16(); return true;
            case 3: value = br.ReadInt16(); return true;
            case 4: value = br.ReadUInt32(); return true;
            case 5: value = br.ReadInt32(); return true;
            case 7: value = br.ReadByte() != 0 ? 1 : 0; return true;
            case 10: value = (long)br.ReadUInt64(); return true;
            case 11: value = br.ReadInt64(); return true;
            default: value = 0; return false;
        }
    }

    private static (bool Mtp, bool DFlash2) ReadValue(
        BinaryReader br, uint valueType, string key, int depth, bool wantMtp, bool wantDf)
    {
        if (depth > 8) throw new InvalidDataException("GGUF 元数据数组嵌套过深");

        (bool, bool) Positive(long value) => (wantMtp && value > 0, wantDf && value > 0);

        switch (valueType)
        {
            case 0: return Positive(br.ReadByte());
            case 1: return Positive(br.ReadSByte());
            case 2: return Positive(br.ReadUInt16());
            case 3: return Positive(br.ReadInt16());
            case 4: return Positive(br.ReadUInt32());
            case 5: return Positive(br.ReadInt32());
            case 6: return Positive((long)br.ReadSingle());
            case 7: return Positive(br.ReadByte() != 0 ? 1 : 0);
            case 8:
                if (wantMtp || wantDf)
                {
                    var text = ReadString(br, MaxMetadataString);
                    var positive = IsPositiveText(text);
                    return (wantMtp && positive, wantDf && positive);
                }
                SkipString(br);
                return (false, false);
            case 9:
            {
                var elementType = br.ReadUInt32();
                var count = br.ReadUInt64();
                if (count > MaxArrayCount) throw new InvalidDataException("GGUF 元数据数组过长");
                var mtp = false;
                var df = false;
                for (ulong i = 0; i < count; i++)
                {
                    var hit = ReadValue(br, elementType, key, depth + 1, wantMtp, wantDf);
                    mtp |= hit.Mtp;
                    df |= hit.DFlash2;
                }
                return (mtp, df);
            }
            case 10: return Positive((long)br.ReadUInt64());
            case 11: return Positive(br.ReadInt64());
            case 12: return Positive((long)br.ReadDouble());
            default: throw new InvalidDataException($"未知 GGUF 元数据值类型：{valueType}");
        }
    }

    private static string ReadString(BinaryReader br, ulong maxLength)
    {
        var len = br.ReadUInt64();
        if (len > maxLength || len > int.MaxValue) throw new InvalidDataException("GGUF 字符串过长");
        var bytes = br.ReadBytes((int)len);
        if (bytes.Length != (int)len) throw new EndOfStreamException();
        return Encoding.UTF8.GetString(bytes);
    }

    private static void SkipString(BinaryReader br)
    {
        var len = br.ReadUInt64();
        if (len > long.MaxValue) throw new InvalidDataException("GGUF 字符串过长");
        SkipBytes(br, (long)len);
    }

    private static void SkipBytes(BinaryReader br, long count)
    {
        if (count < 0 || count > br.BaseStream.Length - br.BaseStream.Position)
            throw new EndOfStreamException();
        br.BaseStream.Seek(count, SeekOrigin.Current);
    }

    private static bool IsMtpMetadataKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        return key.Contains("mtp", StringComparison.OrdinalIgnoreCase) ||
               key.Contains("nextn", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDFlash2MetadataKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        return key.Contains("dflash", StringComparison.OrdinalIgnoreCase) &&
               key.Contains("selector_top_k", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPositiveText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var value = text.Trim();
        return value != "0" &&
               !value.Equals("false", StringComparison.OrdinalIgnoreCase) &&
               !value.Equals("none", StringComparison.OrdinalIgnoreCase) &&
               !value.Equals("off", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMtpTensorName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return name.Contains(".nextn.", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("nextn.", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("_nextn.", StringComparison.OrdinalIgnoreCase) ||
               name.Contains(".mtp.", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("mtp.", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("_mtp.", StringComparison.OrdinalIgnoreCase);
    }
}
