namespace LYBox.Plugin.Shared;

/// <summary>
/// 可选的插件数据目录迁移契约。插件实现该接口后，宿主会在 <see cref="IPlugin.InitializeAsync"/> 前执行迁移。
/// </summary>
public interface IPluginDataMigration
{
    /// <summary>插件数据根下的直接子目录名；可安全自定义，但不得包含路径分隔符、以点开头或使用宿主保留名。版本标记仍绑定 PluginId，防止目录归属错误。</summary>
    string DataDirectoryName { get; }

    /// <summary>当前插件支持的最新数据格式版本，必须为非负整数。</summary>
    int CurrentDataVersion { get; }

    /// <summary>没有版本标记的旧目录所对应的版本，默认 0。</summary>
    int UnversionedDataVersion => 0;

    /// <summary>
    /// 将工作副本从 <paramref name="fromVersion"/> 升级到下一整数版本。
    /// 所有修改必须限制在 <paramref name="directory"/> 内；无法完成时应抛异常，由宿主恢复原目录。
    /// </summary>
    Task UpgradeDataAsync(string directory, int fromVersion, CancellationToken cancellationToken);

    /// <summary>
    /// 合并两份均已升级到当前版本的数据。结果写入 <paramref name="currentDirectory"/>，
    /// 不得移动或删除 <paramref name="legacyDirectory"/> 中的原始文件。
    /// </summary>
    Task MergeDataAsync(string legacyDirectory, string currentDirectory, CancellationToken cancellationToken);
}
