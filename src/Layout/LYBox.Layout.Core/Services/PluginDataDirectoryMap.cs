using System.Collections.Concurrent;

namespace LYBox.Layout.Core.Services;

/// <summary>
/// 当前进程内 PluginId → 自定义数据目录名的映射。
/// 目录名只接受宿主安全校验通过的单个名称；未知插件保持 PluginId 默认布局。
/// </summary>
public sealed class PluginDataDirectoryMap
{
    private readonly ConcurrentDictionary<string, string> _directoryNames = new(StringComparer.Ordinal);

    public void Register(string pluginId, string directoryName)
    {
        PluginPathValidator.ValidatePluginId(pluginId);
        PluginDataMigrationRunner.ValidateDirectoryName(directoryName);
        _directoryNames[pluginId] = directoryName;
    }

    public string GetDirectoryName(string pluginId)
        => _directoryNames.TryGetValue(pluginId, out var directoryName) ? directoryName : pluginId;
}
