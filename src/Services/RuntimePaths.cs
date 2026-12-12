using System.IO;

namespace LlamaManager.Services;

/// <summary>
/// 运行时数据目录（日志等）：位于程序目录下，随程序分发，
/// 便于内网/离线环境下直接查看日志。
/// </summary>
public static class RuntimePaths
{
    /// <summary>程序所在目录。</summary>
    public static string AppDirectory { get; } = AppContext.BaseDirectory;

    /// <summary>日志目录：程序目录下的 logs\。</summary>
    public static string LogDirectory { get; } = Path.Combine(AppDirectory, "logs");

    /// <summary>确保日志目录存在并返回其路径；失败时回退到临时目录。</summary>
    public static string EnsureLogDirectory()
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            return LogDirectory;
        }
        catch
        {
            var fallback = Path.Combine(Path.GetTempPath(), "LlamaManager", "logs");
            try { Directory.CreateDirectory(fallback); } catch { }
            return fallback;
        }
    }
}
