using LYBox.Plugin.Shared.Services;

namespace LYBox.Layout.Core.Services;

/// <summary>
/// 宿主侧 <see cref="IPluginDataDirectoryProvider"/> 实现。
/// 根目录由 <see cref="ApplicationPaths"/> 统一解析：正式发布默认使用启动器旁 <c>data/</c>，
/// 开发输出使用平台用户目录，<c>LYBOX_DATA_ROOT</c> 始终拥有最高优先级。
/// </summary>
public sealed class PluginDataDirectoryProvider : IPluginDataDirectoryProvider
{
    /// <summary>允许通过环境变量覆盖数据根目录，便于便携/CI 场景。</summary>
    public const string DataRootEnvironmentVariable = LYBox.Plugin.Shared.LYBoxEnv.DataRootKey;

    private readonly PluginDataDirectoryMap _directoryMap;

    public string HostDataRoot { get; }

    public PluginDataDirectoryProvider()
        : this(ResolveHostDataRoot(), new PluginDataDirectoryMap())
    {
    }

    public PluginDataDirectoryProvider(PluginDataDirectoryMap directoryMap)
        : this(ResolveHostDataRoot(), directoryMap)
    {
    }

    internal PluginDataDirectoryProvider(string hostDataRoot, PluginDataDirectoryMap? directoryMap = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostDataRoot);
        HostDataRoot = Path.GetFullPath(hostDataRoot);
        _directoryMap = directoryMap ?? new PluginDataDirectoryMap();
        Directory.CreateDirectory(HostDataRoot);
    }

    /// <summary>
    /// 计算宿主数据根目录（不创建）。供 db factory 等需要在 DI 容器构建之前使用。
    /// </summary>
    public static string ResolveHostDataRoot() => ApplicationPaths.Current.DataRoot;

    public string GetPluginDataDirectory(string pluginId)
    {
        var directoryName = _directoryMap.GetDirectoryName(pluginId);
        var dir = PluginPathValidator.GetDirectChildPath(HostDataRoot, directoryName, hostDataDirectory: true);
        Directory.CreateDirectory(dir);
        PluginPathValidator.EnsureRegularPath(new DirectoryInfo(dir));
        return dir;
    }

    public string GetSubDirectory(string pluginId, string subPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subPath);
        var pluginDirectory = GetPluginDataDirectory(pluginId);
        var dir = Path.GetFullPath(Path.Combine(pluginDirectory, subPath));
        if (!PluginPathValidator.IsWithinDirectory(pluginDirectory, dir))
            throw new ArgumentException("Plugin subdirectory must remain inside the plugin data directory.", nameof(subPath));
        Directory.CreateDirectory(dir);
        PluginPathValidator.EnsureRegularPath(new DirectoryInfo(dir));
        return dir;
    }
}
