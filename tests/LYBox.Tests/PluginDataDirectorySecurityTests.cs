using System.Text.Json;
using LYBox.Layout.Core.Services;
using LYBox.Plugin.Shared;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests;

/// <summary>
/// 数据目录边界、保留名、自定义目录映射与迁移 journal 安全性的回归测试。
/// 这些路径直接影响卸载删除范围，必须与宿主实现保持一致。
/// </summary>
public sealed class PluginDataDirectorySecurityTests
{
    [Test]
    public async Task Plugin_ids_reject_traversal_and_unsafe_names()
    {
        var unsafeIds = new[]
        {
            string.Empty, "   ", ".", "..", "../escape", "a/b", @"a\b", @"C:\x",
            "name.", "name ", "CON", "CON.txt", "NUL"
        };

        foreach (var pluginId in unsafeIds)
        {
            await Assert.That(() => PluginPathValidator.ValidatePluginId(pluginId))
                .Throws<ArgumentException>();
        }
    }

    [Test]
    public async Task Plugin_ids_allow_normal_install_directory_names()
    {
        var validIds = new[] { "P1", "plugin-01", "LYBox.Plugin.DateTime", "data", "bin" };

        foreach (var pluginId in validIds)
            PluginPathValidator.ValidatePluginId(pluginId);

        await Assert.That(validIds.Length).IsEqualTo(5);
    }

    [Test]
    public async Task Data_directory_names_reject_host_reserved_and_dot_prefixed_names()
    {
        var reservedNames = new[]
        {
            "Host", "host", "plugins", "logs", "config", "WebView2", "webview2",
            ".migration", "shared", "bin", "data", ".hidden"
        };

        foreach (var name in reservedNames)
        {
            await Assert.That(() => PluginPathValidator.ValidateDataDirectoryName(name))
                .Throws<ArgumentException>();
        }
    }

    [Test]
    public async Task Direct_child_resolution_rejects_traversal_and_containment_is_precise()
    {
        using var fixture = new TempDirectory();
        var root = Path.Combine(fixture.Root, "data");
        Directory.CreateDirectory(root);

        var child = PluginPathValidator.GetDirectChildPath(root, "P1");
        await Assert.That(child).IsEqualTo(Path.Combine(Path.GetFullPath(root), "P1"));
        await Assert.That(() => PluginPathValidator.GetDirectChildPath(root, "../escape"))
            .Throws<ArgumentException>();

        await Assert.That(PluginPathValidator.IsDirectChildDirectory(root, child)).IsTrue();
        await Assert.That(PluginPathValidator.IsDirectChildDirectory(
            root,
            Path.Combine(root, "nested", "P1"))).IsFalse();
        await Assert.That(PluginPathValidator.IsWithinDirectory(
            root,
            Path.Combine(root, "P1", "cache"))).IsTrue();
        // 前缀相同但并非同一根目录的兄弟路径不得判定为包含关系。
        await Assert.That(PluginPathValidator.IsWithinDirectory(
            root,
            Path.Combine(fixture.Root, "data2"))).IsFalse();
    }

    [Test]
    public async Task Data_directory_map_falls_back_to_plugin_id_and_rejects_reserved_names()
    {
        var map = new PluginDataDirectoryMap();
        await Assert.That(map.GetDirectoryName("P1")).IsEqualTo("P1");

        map.Register("P1", "CustomData");
        await Assert.That(map.GetDirectoryName("P1")).IsEqualTo("CustomData");
        await Assert.That(map.GetDirectoryName("P2")).IsEqualTo("P2");

        await Assert.That(() => map.Register("P1", "plugins")).Throws<ArgumentException>();
        await Assert.That(() => map.Register("P1", "../escape")).Throws<ArgumentException>();
        await Assert.That(map.GetDirectoryName("P1")).IsEqualTo("CustomData");
    }

    [Test]
    public async Task Provider_applies_custom_directory_and_keeps_subpaths_inside()
    {
        using var fixture = new TempDirectory();
        var map = new PluginDataDirectoryMap();
        map.Register("P1", "CustomData");
        var provider = new PluginDataDirectoryProvider(fixture.Root, map);

        var dataDirectory = provider.GetPluginDataDirectory("P1");
        await Assert.That(dataDirectory).IsEqualTo(Path.Combine(Path.GetFullPath(fixture.Root), "CustomData"));
        await Assert.That(Directory.Exists(dataDirectory)).IsTrue();
        await Assert.That(provider.GetSubDirectory("P1", "cache"))
            .IsEqualTo(Path.Combine(dataDirectory, "cache"));

        // 未登记映射的插件仍使用 PluginId 同名目录。
        await Assert.That(provider.GetPluginDataDirectory("P2"))
            .IsEqualTo(Path.Combine(Path.GetFullPath(fixture.Root), "P2"));
        await Assert.That(() => provider.GetSubDirectory("P1", "../escape"))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task Pending_journal_pointing_outside_data_root_is_rejected_without_moving_data()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var target = Path.Combine(dataRoot, "P1");
        var outside = Path.Combine(fixture.Root, "outside-staging");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(outside);
        await File.WriteAllTextAsync(Path.Combine(target, "state.txt"), "original");
        await File.WriteAllTextAsync(Path.Combine(outside, "keep.txt"), "keep");
        var journalDirectory = Path.Combine(dataRoot, ".migration");
        Directory.CreateDirectory(journalDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(journalDirectory, "plugin-P1-commit.json"),
            JsonSerializer.Serialize(new
            {
                pluginId = "P1",
                target,
                staging = outside,
                previous = Path.Combine(dataRoot, ".previous-P1-x"),
                targetExisted = true
            }));

        var runner = new PluginDataMigrationRunner(dataRoot);
        await Assert.That(() => runner.MigrateAsync("P1", new NoopMigration()))
            .Throws<InvalidDataException>();

        await Assert.That(File.ReadAllText(Path.Combine(target, "state.txt"))).IsEqualTo("original");
        await Assert.That(File.Exists(Path.Combine(outside, "keep.txt"))).IsTrue();
    }

    [Test]
    public async Task Pending_journal_for_another_plugin_is_ignored()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var journalDirectory = Path.Combine(dataRoot, ".migration");
        Directory.CreateDirectory(journalDirectory);
        var otherJournal = Path.Combine(journalDirectory, "plugin-P2-commit.json");
        await File.WriteAllTextAsync(otherJournal, JsonSerializer.Serialize(new
        {
            pluginId = "P2",
            target = Path.Combine(dataRoot, "P2"),
            staging = Path.Combine(fixture.Root, "outside"),
            previous = Path.Combine(dataRoot, ".previous-P2")
        }));

        var runner = new PluginDataMigrationRunner(dataRoot);
        await runner.MigrateAsync("P1", new NoopMigration());

        await Assert.That(File.Exists(otherJournal)).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(dataRoot, "P1"))).IsTrue();
    }

    [Test]
    public async Task First_time_duplicate_staging_requires_manual_recovery_and_keeps_both_copies()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var target = Path.Combine(dataRoot, "P1");
        var staging = Path.Combine(dataRoot, ".migration-P1-new");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(staging);
        await File.WriteAllTextAsync(Path.Combine(target, "state.txt"), "original");
        await File.WriteAllTextAsync(Path.Combine(staging, "state.txt"), "staged");
        var journalDirectory = Path.Combine(dataRoot, ".migration");
        Directory.CreateDirectory(journalDirectory);
        var journalPath = Path.Combine(journalDirectory, "plugin-P1-commit.json");
        await File.WriteAllTextAsync(journalPath, JsonSerializer.Serialize(new
        {
            pluginId = "P1",
            target,
            staging,
            previous = Path.Combine(dataRoot, ".previous-P1-none"),
            targetExisted = false
        }));

        var runner = new PluginDataMigrationRunner(dataRoot);
        await Assert.That(() => runner.MigrateAsync("P1", new NoopMigration()))
            .Throws<IOException>();

        await Assert.That(File.ReadAllText(Path.Combine(target, "state.txt"))).IsEqualTo("original");
        await Assert.That(File.ReadAllText(Path.Combine(staging, "state.txt"))).IsEqualTo("staged");
        await Assert.That(File.Exists(journalPath)).IsTrue();
    }

    [Test]
    public async Task Uninstall_removes_only_declared_custom_data_directory()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var pluginsDirectory = Path.Combine(dataRoot, "plugins");
        var installDirectory = Path.Combine(pluginsDirectory, "P1");
        Directory.CreateDirectory(installDirectory);
        await File.WriteAllTextAsync(Path.Combine(installDirectory, "plugin.json"), """
            {"pluginId":"P1","name":"Fake","version":"1.0.0","assembly":"P1.dll","state":"PendingUninstall","dataDirectoryName":"CustomData"}
            """);
        var customData = Path.Combine(dataRoot, "CustomData");
        var defaultData = Path.Combine(dataRoot, "P1");
        var siblingData = Path.Combine(dataRoot, "Sibling");
        Directory.CreateDirectory(customData);
        Directory.CreateDirectory(defaultData);
        Directory.CreateDirectory(siblingData);
        await File.WriteAllTextAsync(Path.Combine(customData, "user.txt"), "custom");
        await File.WriteAllTextAsync(Path.Combine(defaultData, "legacy.txt"), "legacy");
        await File.WriteAllTextAsync(Path.Combine(siblingData, "other.txt"), "other");
        var paths = ApplicationPaths.Resolve(new ApplicationPathProbe
        {
            AppBaseDirectory = Path.Combine(fixture.Root, "app"),
            UserDataRoot = Path.Combine(fixture.Root, "legacy-user"),
            DataRootOverride = dataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        });

        using var loader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);

        await Assert.That(Directory.Exists(installDirectory)).IsFalse();
        await Assert.That(Directory.Exists(customData)).IsFalse();
        // 自定义目录之外的默认目录与兄弟插件数据必须保留。
        await Assert.That(File.Exists(Path.Combine(defaultData, "legacy.txt"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(siblingData, "other.txt"))).IsTrue();
    }

    private sealed class NoopMigration : IPluginDataMigration
    {
        public string DataDirectoryName => "P1";
        public int CurrentDataVersion => 0;

        public Task UpgradeDataAsync(string directory, int fromVersion, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task MergeDataAsync(string legacyDirectory, string currentDirectory, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Root { get; } =
            Path.Combine(Path.GetTempPath(), "lybox-path-security-" + Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Root);

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
            catch
            {
                // 测试清理失败不应掩盖断言结果。
            }
        }
    }
}
