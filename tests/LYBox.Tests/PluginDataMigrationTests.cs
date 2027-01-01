using System.Text.Json;
using LYBox.Layout.Core.Services;
using LYBox.Plugin.Shared;
using LYBox.Plugin.Shared.Models;
using LYBox.Plugin.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests;

public sealed class PluginDataMigrationTests
{
    [Test]
    public async Task Migration_upgrades_working_copy_and_writes_version_marker()
    {
        using var fixture = new TempDirectory();
        var migration = new FakeMigration { CurrentDataVersion = 2 };
        var runner = new PluginDataMigrationRunner(fixture.Root);
        var dataDirectory = Path.Combine(fixture.Root, "P1");
        Directory.CreateDirectory(dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(dataDirectory, "state.txt"), "legacy");

        await runner.MigrateAsync("P1", migration);

        await Assert.That(migration.Upgrades.SequenceEqual([0, 1])).IsTrue();
        await Assert.That(File.ReadAllText(Path.Combine(dataDirectory, "state.txt"))).IsEqualTo("v2");
        await Assert.That(Directory.GetFiles(dataDirectory, ".lybox-data-version").Length).IsEqualTo(1);
    }

    [Test]
    public async Task Failed_upgrade_preserves_original_and_can_be_retried()
    {
        using var fixture = new TempDirectory();
        var migration = new FakeMigration { CurrentDataVersion = 1, Fail = true };
        var runner = new PluginDataMigrationRunner(fixture.Root);
        var dataDirectory = Path.Combine(fixture.Root, "P1");
        Directory.CreateDirectory(dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(dataDirectory, "state.txt"), "original");

        await Assert.That(() => runner.MigrateAsync("P1", migration)).Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(dataDirectory, "state.txt"))).IsEqualTo("original");

        migration.Fail = false;
        await runner.MigrateAsync("P1", migration);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(dataDirectory, "state.txt"))).IsEqualTo("v1");
    }

    [Test]
    public async Task Legacy_merge_runs_after_both_copies_are_upgraded()
    {
        using var fixture = new TempDirectory();
        var legacy = Path.Combine(fixture.Root, "legacy-source");
        Directory.CreateDirectory(legacy);
        await File.WriteAllTextAsync(Path.Combine(legacy, "legacy.txt"), "old");
        var migration = new FakeMigration { CurrentDataVersion = 1 };
        var dataRoot = Path.Combine(fixture.Root, "data");
        var runner = new PluginDataMigrationRunner(dataRoot);

        await runner.MigrateAsync("P1", migration, legacy);

        await Assert.That(migration.MergeCalls).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(legacy, "legacy.txt"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(dataRoot, "P1", "legacy.txt"))).IsTrue();
    }

    [Test]
    public async Task Unsafe_or_reserved_directory_names_are_rejected()
    {
        foreach (var name in new[] { "../escape", "a/b", "Host", "plugins", ".hidden" })
        {
            await Assert.That(() => PluginDataMigrationRunner.ValidateDirectoryName(name))
                .Throws<ArgumentException>();
        }
    }

    [Test]
    public async Task Data_directory_provider_rejects_invalid_ids_and_escaping_subpaths()
    {
        using var fixture = new TempDirectory();
        var provider = new PluginDataDirectoryProvider(fixture.Root);

        var dataDirectory = provider.GetPluginDataDirectory("P1");
        await Assert.That(Path.GetFullPath(dataDirectory)).IsEqualTo(Path.Combine(fixture.Root, "P1"));
        await Assert.That(provider.GetSubDirectory("P1", "cache")).IsEqualTo(Path.Combine(dataDirectory, "cache"));
        await Assert.That(() => provider.GetPluginDataDirectory("../escape")).Throws<ArgumentException>();
        await Assert.That(() => provider.GetSubDirectory("P1", "../escape")).Throws<ArgumentException>();
        await Assert.That(Directory.Exists(Path.Combine(fixture.Root, "escape"))).IsFalse();
    }

    [Test]
    public async Task Only_plugins_inside_managed_install_directory_are_eligible()
    {
        using var fixture = new TempDirectory();
        var pluginsDirectory = Path.Combine(fixture.Root, "plugins");
        var loader = PluginLoader.CreateTransient([], pluginsDirectory);
        // 安装目录名来自插件包/仓库文件夹，不必等于清单 PluginId。
        var managedDirectory = Path.Combine(pluginsDirectory, "LYBox.Plugin.DateTime");
        Directory.CreateDirectory(managedDirectory);
        var managedAssemblyPath = Path.Combine(managedDirectory, "P1.dll");
        await File.WriteAllTextAsync(managedAssemblyPath, string.Empty);
        var managedInfo = new PluginInfo
        {
            PluginId = "P1",
            InstallPath = managedDirectory,
            AssemblyPath = managedAssemblyPath
        };
        var externalDirectory = Path.Combine(fixture.Root, "external", "P1");
        var externalInfo = managedInfo with
        {
            InstallPath = externalDirectory,
            AssemblyPath = Path.Combine(externalDirectory, "P1.dll")
        };

        await Assert.That(loader.IsTrustedForDataMigration(managedInfo)).IsTrue();
        await Assert.That(loader.IsTrustedForDataMigration(externalInfo)).IsFalse();
        await Assert.That(loader.IsTrustedForDataMigration(managedInfo with { PluginId = "../escape" })).IsFalse();
        await Assert.That(loader.IsTrustedForDataMigration(managedInfo with { AssemblyPath = Path.Combine(fixture.Root, "P1.dll") })).IsFalse();
        var nestedDirectory = Path.Combine(managedDirectory, "nested");
        Directory.CreateDirectory(nestedDirectory);
        await Assert.That(loader.IsTrustedForDataMigration(managedInfo with
        {
            InstallPath = nestedDirectory,
            AssemblyPath = Path.Combine(nestedDirectory, "P1.dll")
        })).IsFalse();
    }

    [Test]
    public async Task Multiple_legacy_sources_merge_once_and_failed_merge_can_retry()
    {
        using var fixture = new TempDirectory();
        var first = Path.Combine(fixture.Root, "legacy-a");
        var second = Path.Combine(fixture.Root, "legacy-b");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        await File.WriteAllTextAsync(Path.Combine(first, "a.txt"), "a");
        await File.WriteAllTextAsync(Path.Combine(second, "b.txt"), "b");
        var migration = new FakeMigration { CurrentDataVersion = 1 };
        var runner = new PluginDataMigrationRunner(Path.Combine(fixture.Root, "data"));

        await runner.MigrateAsync("P1", migration, [first, second]);

        await Assert.That(migration.MergeCalls).IsEqualTo(2);
        await Assert.That(File.Exists(Path.Combine(fixture.Root, "data", "P1", "a.txt"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(fixture.Root, "data", "P1", "b.txt"))).IsTrue();

        migration.MergeCalls = 0;
        await runner.MigrateAsync("P1", migration, [first, second]);
        await Assert.That(migration.MergeCalls).IsEqualTo(0);

        var failing = new FakeMigration { CurrentDataVersion = 1, FailMergeSource = "b.txt" };
        var retryDataRoot = Path.Combine(fixture.Root, "retry-data");
        var retryRunner = new PluginDataMigrationRunner(retryDataRoot);
        await Assert.That(() => retryRunner.MigrateAsync("P1", failing, [first, second])).Throws<InvalidDataException>();
        await Assert.That(Directory.Exists(Path.Combine(retryDataRoot, "P1"))).IsFalse();
        failing.FailMergeSource = null;
        await retryRunner.MigrateAsync("P1", failing, [first, second]);
        await Assert.That(failing.MergeCalls).IsEqualTo(4); // 首次 2 次（第二次失败）+ 重试 2 次；失败尝试不记完成。
    }

    [Test]
    public async Task Loader_persists_retryable_migration_state_and_merges_legacy_snapshot_once()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var userRoot = Path.Combine(fixture.Root, "legacy-user");
        var appBase = Path.Combine(fixture.Root, "app");
        var pluginsDirectory = Path.Combine(dataRoot, "plugins");
        var installDirectory = Path.Combine(pluginsDirectory, "LYBox.Plugin.Fake");
        Directory.CreateDirectory(installDirectory);
        var assemblyPath = Path.Combine(installDirectory, "Fake.dll");
        await File.WriteAllTextAsync(assemblyPath, string.Empty);
        await File.WriteAllTextAsync(Path.Combine(installDirectory, "plugin.json"), """
            {
              "pluginId": "P1",
              "name": "Fake",
              "version": "1.0.0",
              "assembly": "Fake.dll",
              "state": "Installed"
            }
            """);
        var legacyDirectory = Path.Combine(userRoot, "P1");
        Directory.CreateDirectory(legacyDirectory);
        await File.WriteAllTextAsync(Path.Combine(legacyDirectory, "legacy.txt"), "old");
        var currentDataDirectory = Path.Combine(dataRoot, "P1");
        Directory.CreateDirectory(currentDataDirectory);
        await File.WriteAllTextAsync(Path.Combine(currentDataDirectory, "state.txt"), "original");

        var paths = ApplicationPaths.Resolve(new ApplicationPathProbe
        {
            AppBaseDirectory = appBase,
            UserDataRoot = userRoot,
            DataRootOverride = dataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        });
        var firstMigration = new FakePlugin { CurrentDataVersion = 1, Fail = true };
        var firstLoader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        try
        {
            firstLoader.SeedDiscoveredPluginForTesting("P1", firstMigration);
            await firstLoader.InitializeAllPluginsAsync(new ServiceCollection());

            await Assert.That(firstLoader.GetPlugin("P1")!.State).IsEqualTo(PluginState.Error);
            var manifestAfterFailure = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(installDirectory, "plugin.json"))).RootElement;
            await Assert.That(manifestAfterFailure.GetProperty("state").GetString()).IsEqualTo("Installed");
            await Assert.That(manifestAfterFailure.TryGetProperty("errorMessage", out _)).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(currentDataDirectory, "state.txt"))).IsEqualTo("original");
            await Assert.That(File.Exists(Path.Combine(currentDataDirectory, ".lybox-data-version"))).IsFalse();
        }
        finally
        {
            firstLoader.Dispose();
        }

        var secondMigration = new FakePlugin { CurrentDataVersion = 1 };
        var secondLoader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        try
        {
            var restored = secondLoader.GetPlugin("P1");
            await Assert.That(restored!.State).IsEqualTo(PluginState.Installed);
            secondLoader.SeedDiscoveredPluginForTesting("P1", secondMigration);
            await secondLoader.InitializeAllPluginsAsync(new ServiceCollection());

            await Assert.That(secondMigration.InitializeCalls).IsEqualTo(1);
            await Assert.That(secondMigration.MergeCalls).IsEqualTo(1);
            await Assert.That(File.Exists(Path.Combine(dataRoot, "P1", "legacy.txt"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(legacyDirectory, "legacy.txt"))).IsTrue();
        }
        finally
        {
            secondLoader.Dispose();
        }

        var thirdMigration = new FakePlugin { CurrentDataVersion = 1 };
        var thirdLoader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        try
        {
            thirdLoader.SeedDiscoveredPluginForTesting("P1", thirdMigration);
            await thirdLoader.InitializeAllPluginsAsync(new ServiceCollection());
            await Assert.That(thirdMigration.MergeCalls).IsEqualTo(0);
            await Assert.That(thirdMigration.InitializeCalls).IsEqualTo(1);
        }
        finally
        {
            thirdLoader.Dispose();
        }
    }

    [Test]
    public async Task Initialization_failure_after_successful_migration_remains_error()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var userRoot = Path.Combine(fixture.Root, "legacy-user");
        var pluginsDirectory = Path.Combine(dataRoot, "plugins");
        var installDirectory = Path.Combine(pluginsDirectory, "P1");
        Directory.CreateDirectory(installDirectory);
        await File.WriteAllTextAsync(Path.Combine(installDirectory, "P1.dll"), string.Empty);
        await File.WriteAllTextAsync(Path.Combine(installDirectory, "plugin.json"), """
            {"pluginId":"P1","name":"Fake","version":"1.0.0","assembly":"P1.dll","state":"Installed"}
            """);
        var paths = ApplicationPaths.Resolve(new ApplicationPathProbe
        {
            AppBaseDirectory = Path.Combine(fixture.Root, "app"),
            UserDataRoot = userRoot,
            DataRootOverride = dataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        });
        var plugin = new FakePlugin { CurrentDataVersion = 1, FailInitialization = true };
        var loader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        try
        {
            loader.SeedDiscoveredPluginForTesting("P1", plugin);
            await loader.InitializeAllPluginsAsync(new ServiceCollection());

            await Assert.That(loader.GetPlugin("P1")!.State).IsEqualTo(PluginState.Error);
            var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(installDirectory, "plugin.json"))).RootElement;
            await Assert.That(json.GetProperty("state").GetString()).IsEqualTo("Error");
            await Assert.That(json.GetProperty("errorMessage").GetString()).Contains("Plugin initialization failed");
        }
        finally
        {
            loader.Dispose();
        }
    }

    [Test]
    public async Task Only_legacy_migration_errors_are_restored_to_retryable_installed_state()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var pluginsDirectory = Path.Combine(dataRoot, "plugins");
        var installDirectory = Path.Combine(pluginsDirectory, "P1");
        Directory.CreateDirectory(installDirectory);
        var manifestPath = Path.Combine(installDirectory, "plugin.json");
        var paths = ApplicationPaths.Resolve(new ApplicationPathProbe
        {
            AppBaseDirectory = Path.Combine(fixture.Root, "app"),
            UserDataRoot = Path.Combine(fixture.Root, "legacy-user"),
            DataRootOverride = dataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        });

        File.WriteAllText(manifestPath, """
            {"pluginId":"P1","name":"Fake","version":"1.0.0","assembly":"P1.dll","state":"Error","errorMessage":"Plugin data migration failed: old failure"}
            """);
        var migrationLoader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        try
        {
            await Assert.That(migrationLoader.GetPlugin("P1")!.State).IsEqualTo(PluginState.Installed);
        }
        finally
        {
            migrationLoader.Dispose();
        }

        File.WriteAllText(manifestPath, """
            {"pluginId":"P1","name":"Fake","version":"1.0.0","assembly":"P1.dll","state":"Error","errorMessage":"Plugin initialization failed: bad plugin"}
            """);
        var initializationLoader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        try
        {
            await Assert.That(initializationLoader.GetPlugin("P1")!.State).IsEqualTo(PluginState.Error);
        }
        finally
        {
            initializationLoader.Dispose();
        }
    }

    [Test]
    public async Task Legacy_plugin_snapshots_are_discovered_without_including_current_data_root()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var userRoot = Path.Combine(fixture.Root, "legacy-user");
        var appBase = Path.Combine(fixture.Root, "app");
        var userSnapshot = Path.Combine(userRoot, "P1");
        var appSnapshot = Path.Combine(appBase, "config", "P1");
        var currentSnapshot = Path.Combine(dataRoot, "P1");
        Directory.CreateDirectory(userSnapshot);
        Directory.CreateDirectory(appSnapshot);
        Directory.CreateDirectory(currentSnapshot);
        var paths = ApplicationPaths.Resolve(new ApplicationPathProbe
        {
            AppBaseDirectory = appBase,
            UserDataRoot = userRoot,
            DataRootOverride = dataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        });

        var directories = new ApplicationDataMigration(paths).GetLegacyPluginDataDirectories("P1");

        await Assert.That(directories.Count).IsEqualTo(2);
        await Assert.That(directories.Contains(userSnapshot)).IsTrue();
        await Assert.That(directories.Contains(appSnapshot)).IsTrue();
        await Assert.That(directories.Contains(currentSnapshot)).IsFalse();

        // DataRoot 位于旧用户根内部时，旧根不能整体跳过；只排除当前插件目标。
        var nestedDataRoot = Path.Combine(userRoot, "nested-data");
        var nestedTarget = Path.Combine(nestedDataRoot, "P1");
        Directory.CreateDirectory(nestedTarget);
        var nestedPaths = ApplicationPaths.Resolve(new ApplicationPathProbe
        {
            AppBaseDirectory = appBase,
            UserDataRoot = userRoot,
            DataRootOverride = nestedDataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        });
        var nestedDirectories = new ApplicationDataMigration(nestedPaths).GetLegacyPluginDataDirectories("P1");
        await Assert.That(nestedDirectories.Contains(userSnapshot)).IsTrue();
        await Assert.That(nestedDirectories.Contains(nestedTarget)).IsFalse();
    }

    [Test]
    public async Task Custom_safe_data_directory_is_supported_and_legacy_id_directory_is_also_considered()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var userRoot = Path.Combine(fixture.Root, "legacy-user");
        Directory.CreateDirectory(userRoot);
        Directory.CreateDirectory(Path.Combine(userRoot, "P1"));
        Directory.CreateDirectory(Path.Combine(userRoot, "CustomData"));
        Directory.CreateDirectory(Path.Combine(userRoot, "config", "P1"));
        await File.WriteAllTextAsync(Path.Combine(userRoot, "P1", "id.txt"), string.Empty);
        await File.WriteAllTextAsync(Path.Combine(userRoot, "CustomData", "custom.txt"), string.Empty);
        await File.WriteAllTextAsync(Path.Combine(userRoot, "config", "P1", "legacy-config.txt"), string.Empty);
        var paths = ApplicationPaths.Resolve(new ApplicationPathProbe
        {
            AppBaseDirectory = Path.Combine(fixture.Root, "app"),
            UserDataRoot = userRoot,
            DataRootOverride = dataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        });
        var legacy = new ApplicationDataMigration(paths)
            .GetLegacyPluginDataDirectories("P1", "CustomData");
        var migration = new FakeMigration { DataDirectoryNameValue = "CustomData", CurrentDataVersion = 1 };

        await new PluginDataMigrationRunner(dataRoot).MigrateAsync("P1", migration, legacy);

        await Assert.That(Directory.Exists(Path.Combine(dataRoot, "CustomData"))).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(dataRoot, "P1"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(dataRoot, "CustomData", "id.txt"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(dataRoot, "CustomData", "custom.txt"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(dataRoot, "CustomData", "legacy-config.txt"))).IsTrue();
    }

    [Test]
    public async Task Custom_directory_flows_to_plugin_info_provider_restart_and_uninstall()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var pluginsDirectory = Path.Combine(dataRoot, "plugins");
        var installDirectory = Path.Combine(pluginsDirectory, "P1");
        var oldDefaultDirectory = Path.Combine(dataRoot, "P1");
        Directory.CreateDirectory(installDirectory);
        Directory.CreateDirectory(oldDefaultDirectory);
        await File.WriteAllTextAsync(Path.Combine(installDirectory, "P1.dll"), string.Empty);
        await File.WriteAllTextAsync(Path.Combine(oldDefaultDirectory, "existing-state.txt"), "keep");
        var manifestPath = Path.Combine(installDirectory, "plugin.json");
        await File.WriteAllTextAsync(manifestPath, """
            {"pluginId":"P1","name":"Fake","version":"1.0.0","assembly":"P1.dll","state":"Installed"}
            """);
        var paths = CreatePaths(fixture, dataRoot);
        var map = new PluginDataDirectoryMap();
        var loader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths, map);
        var services = new ServiceCollection();
        services.AddSingleton(map);
        services.AddSingleton<IPluginDataDirectoryProvider>(new PluginDataDirectoryProvider(dataRoot, map));
        try
        {
            loader.SeedDiscoveredPluginForTesting("P1", new FakePlugin
            {
                CurrentDataVersion = 1,
                DataDirectoryNameValue = "CustomData"
            });
            await loader.InitializeAllPluginsAsync(services);

            var info = loader.GetPlugin("P1")!;
            var expectedDirectory = Path.Combine(dataRoot, "CustomData");
            await Assert.That(info.DataDirectory).IsEqualTo(expectedDirectory);
            await Assert.That(info.DataDirectoryName).IsEqualTo("CustomData");
            var provider = services.BuildServiceProvider().GetRequiredService<IPluginDataDirectoryProvider>();
            await Assert.That(provider.GetPluginDataDirectory("P1")).IsEqualTo(expectedDirectory);
            await Assert.That(File.Exists(Path.Combine(expectedDirectory, "existing-state.txt"))).IsTrue();
            var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath)).RootElement;
            await Assert.That(manifest.GetProperty("dataDirectoryName").GetString()).IsEqualTo("CustomData");
        }
        finally
        {
            loader.Dispose();
        }

        var restarted = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        try
        {
            await Assert.That(restarted.GetPlugin("P1")!.DataDirectory)
                .IsEqualTo(Path.Combine(dataRoot, "CustomData"));
        }
        finally
        {
            restarted.Dispose();
        }

        await File.WriteAllTextAsync(manifestPath, """
            {"pluginId":"P1","name":"Fake","version":"1.0.0","assembly":"P1.dll","state":"PendingUninstall","dataDirectoryName":"CustomData"}
            """);
        using var uninstallLoader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        await Assert.That(Directory.Exists(Path.Combine(dataRoot, "CustomData"))).IsFalse();
    }

    [Test]
    public async Task All_pre_execution_migration_errors_are_retryable_not_initialization_errors()
    {
        foreach (var failure in Enum.GetValues<MigrationFailureKind>())
        {
            using var fixture = new TempDirectory();
            var dataRoot = Path.Combine(fixture.Root, "data");
            var pluginsDirectory = Path.Combine(dataRoot, "plugins");
            var installDirectory = Path.Combine(pluginsDirectory, "P1");
            Directory.CreateDirectory(installDirectory);
            await File.WriteAllTextAsync(Path.Combine(installDirectory, "P1.dll"), string.Empty);
            var manifestPath = Path.Combine(installDirectory, "plugin.json");
            await File.WriteAllTextAsync(manifestPath, """
                {"pluginId":"P1","name":"Fake","version":"1.0.0","assembly":"P1.dll","state":"Installed"}
                """);
            var paths = CreatePaths(fixture, dataRoot);
            var migration = new FakePlugin
            {
                CurrentDataVersion = 1,
                DataDirectoryNameValue = failure == MigrationFailureKind.InvalidDirectoryName ? "bad/name" : "P1"
            };
            if (failure == MigrationFailureKind.NewerVersion)
            {
                Directory.CreateDirectory(Path.Combine(dataRoot, "P1"));
                await File.WriteAllTextAsync(Path.Combine(dataRoot, "P1", ".lybox-data-version"), """
                    {"pluginId":"P1","version":99,"mergedLegacySources":[]}
                    """);
            }
            else if (failure == MigrationFailureKind.TargetIsFile)
            {
                Directory.CreateDirectory(dataRoot);
                await File.WriteAllTextAsync(Path.Combine(dataRoot, "P1"), "not a directory");
            }

            var loader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
            try
            {
                loader.SeedDiscoveredPluginForTesting("P1", migration);
                await loader.InitializeAllPluginsAsync(new ServiceCollection());

                var errorMessage = loader.GetPlugin("P1")!.ErrorMessage;
                if (errorMessage is null)
                    throw new InvalidOperationException($"No migration error was recorded for scenario {failure}.");
                await Assert.That(errorMessage).Contains("Plugin data migration failed");
                await Assert.That(errorMessage).DoesNotContain("Plugin initialization failed");
                var json = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath)).RootElement;
                await Assert.That(json.GetProperty("state").GetString()).IsEqualTo("Installed");
                await Assert.That(json.GetProperty("errorMessage").GetString()).Contains("Plugin data migration failed");
            }
            finally
            {
                loader.Dispose();
            }
        }
    }

    [Test]
    public async Task Successful_retry_clears_persisted_migration_error()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var pluginsDirectory = Path.Combine(dataRoot, "plugins");
        var installDirectory = Path.Combine(pluginsDirectory, "P1");
        Directory.CreateDirectory(installDirectory);
        var manifestPath = Path.Combine(installDirectory, "plugin.json");
        await File.WriteAllTextAsync(manifestPath, """
            {"pluginId":"P1","name":"Fake","version":"1.0.0","assembly":"P1.dll","state":"Error","errorMessage":"Plugin data migration failed: old failure"}
            """);
        var paths = CreatePaths(fixture, dataRoot);
        var loader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);
        try
        {
            var plugin = new FakePlugin { CurrentDataVersion = 0 };
            loader.SeedDiscoveredPluginForTesting("P1", plugin);
            await loader.InitializeAllPluginsAsync(new ServiceCollection());

            await Assert.That(loader.GetPlugin("P1")!.State).IsEqualTo(PluginState.Loaded);
            await Assert.That(loader.GetPlugin("P1")!.ErrorMessage).IsNull();
            var json = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath)).RootElement;
            await Assert.That(json.GetProperty("state").GetString()).IsEqualTo("Loaded");
            await Assert.That(json.TryGetProperty("errorMessage", out _)).IsFalse();
        }
        finally
        {
            loader.Dispose();
        }
    }

    [Test]
    public async Task Reserved_plugin_id_cannot_delete_plugins_or_logs_on_uninstall()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var pluginsDirectory = Path.Combine(dataRoot, "plugins");
        var logsDirectory = Path.Combine(dataRoot, "logs");
        var pendingDirectory = Path.Combine(pluginsDirectory, "Pending");
        var pendingLogDirectory = Path.Combine(pluginsDirectory, "PendingLog");
        var pendingConfigDirectory = Path.Combine(pluginsDirectory, "PendingConfig");
        var pendingWebViewDirectory = Path.Combine(pluginsDirectory, "PendingWebView");
        var siblingDirectory = Path.Combine(pluginsDirectory, "Sibling");
        Directory.CreateDirectory(pendingDirectory);
        Directory.CreateDirectory(pendingLogDirectory);
        Directory.CreateDirectory(pendingConfigDirectory);
        Directory.CreateDirectory(pendingWebViewDirectory);
        Directory.CreateDirectory(siblingDirectory);
        Directory.CreateDirectory(logsDirectory);
        await File.WriteAllTextAsync(Path.Combine(logsDirectory, "host.log"), "keep");
        await File.WriteAllTextAsync(Path.Combine(siblingDirectory, "plugin.json"), """
            {"pluginId":"Sibling","name":"Sibling","version":"1.0.0","assembly":"Sibling.dll","state":"Installed"}
            """);
        await File.WriteAllTextAsync(Path.Combine(pendingDirectory, "plugin.json"), """
            {"pluginId":"plugins","name":"Evil","version":"1.0.0","assembly":"Evil.dll","state":"PendingUninstall"}
            """);
        await File.WriteAllTextAsync(Path.Combine(pendingLogDirectory, "plugin.json"), """
            {"pluginId":"logs","name":"EvilLog","version":"1.0.0","assembly":"Evil.dll","state":"PendingUninstall"}
            """);
        await File.WriteAllTextAsync(Path.Combine(pendingConfigDirectory, "plugin.json"), """
            {"pluginId":"config","name":"EvilConfig","version":"1.0.0","assembly":"Evil.dll","state":"PendingUninstall"}
            """);
        await File.WriteAllTextAsync(Path.Combine(pendingWebViewDirectory, "plugin.json"), """
            {"pluginId":"WebView2","name":"EvilWebView","version":"1.0.0","assembly":"Evil.dll","state":"PendingUninstall"}
            """);
        var configDirectory = Path.Combine(dataRoot, "config");
        var webViewDirectory = Path.Combine(dataRoot, "WebView2");
        Directory.CreateDirectory(configDirectory);
        Directory.CreateDirectory(webViewDirectory);
        await File.WriteAllTextAsync(Path.Combine(configDirectory, "settings.json"), "keep");
        await File.WriteAllTextAsync(Path.Combine(webViewDirectory, "browser-data.bin"), "keep");
        var paths = CreatePaths(fixture, dataRoot);

        using var loader = PluginLoader.CreateManifestBackedForTesting(pluginsDirectory, paths);

        await Assert.That(Directory.Exists(pluginsDirectory)).IsTrue();
        await Assert.That(Directory.Exists(siblingDirectory)).IsTrue();
        await Assert.That(Directory.Exists(logsDirectory)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(logsDirectory, "host.log"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(configDirectory, "settings.json"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(webViewDirectory, "browser-data.bin"))).IsTrue();
    }

    [Test]
    public async Task Pending_commit_recovers_between_moves_and_completed_target()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var target = Path.Combine(dataRoot, "P1");
        var previous = Path.Combine(dataRoot, ".previous-P1-old");
        var staging = Path.Combine(dataRoot, ".migration-P1-new");
        var journalDirectory = Path.Combine(dataRoot, ".migration");
        Directory.CreateDirectory(previous);
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(journalDirectory);
        await File.WriteAllTextAsync(Path.Combine(previous, "old.txt"), "old");
        await File.WriteAllTextAsync(Path.Combine(staging, "new.txt"), "new");
        var journalPath = Path.Combine(journalDirectory, "plugin-P1-commit.json");
        await File.WriteAllTextAsync(journalPath, JsonSerializer.Serialize(new
        {
            pluginId = "P1",
            target,
            staging,
            previous
        }));

        var migration = new FakeMigration { CurrentDataVersion = 0 };
        await new PluginDataMigrationRunner(dataRoot).MigrateAsync("P1", migration);

        await Assert.That(File.Exists(Path.Combine(target, "new.txt"))).IsTrue();
        await Assert.That(Directory.Exists(previous)).IsFalse();
        await Assert.That(File.Exists(journalPath)).IsFalse();

        Directory.CreateDirectory(previous);
        await File.WriteAllTextAsync(Path.Combine(previous, "old-backup.txt"), "backup");
        await File.WriteAllTextAsync(journalPath, JsonSerializer.Serialize(new
        {
            pluginId = "P1",
            target,
            staging,
            previous
        }));
        await new PluginDataMigrationRunner(dataRoot).MigrateAsync("P1", migration);
        await Assert.That(Directory.Exists(previous)).IsFalse();
        await Assert.That(File.Exists(Path.Combine(target, "new.txt"))).IsTrue();
    }

    [Test]
    public async Task Pending_journal_before_first_time_commit_discards_only_staging_copy()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var target = Path.Combine(dataRoot, "P1");
        var previous = Path.Combine(dataRoot, ".previous-P1-old");
        var staging = Path.Combine(dataRoot, ".migration-P1-new");
        var journalDirectory = Path.Combine(dataRoot, ".migration");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(journalDirectory);
        await File.WriteAllTextAsync(Path.Combine(target, "state.txt"), "original");
        await File.WriteAllTextAsync(Path.Combine(staging, "state.txt"), "staged");
        var journalPath = Path.Combine(journalDirectory, "plugin-P1-commit.json");
        await File.WriteAllTextAsync(journalPath, JsonSerializer.Serialize(new
        {
            pluginId = "P1",
            target,
            staging,
            previous,
            targetExisted = true
        }));

        await new PluginDataMigrationRunner(dataRoot).MigrateAsync("P1", new FakeMigration { CurrentDataVersion = 1 });

        await Assert.That(File.ReadAllText(Path.Combine(target, "state.txt"))).IsEqualTo("v1");
        await Assert.That(Directory.Exists(staging)).IsFalse();
    }

    [Test]
    public async Task Plugin_migrations_are_serialized_across_concurrent_runners()
    {
        using var fixture = new TempDirectory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new BlockingMigration(started, release);
        var dataRoot = Path.Combine(fixture.Root, "data");
        Directory.CreateDirectory(Path.Combine(dataRoot, "P1"));
        await File.WriteAllTextAsync(Path.Combine(dataRoot, "P1", "state.txt"), "legacy");
        var runner = new PluginDataMigrationRunner(dataRoot);

        var firstTask = runner.MigrateAsync("P1", first);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var secondTask = runner.MigrateAsync("P1", new FakeMigration { CurrentDataVersion = 1 });
        var completedFirst = await Task.WhenAny(firstTask, Task.Delay(150));
        await Assert.That(completedFirst).IsNotEqualTo(firstTask);
        await Assert.That(secondTask.IsCompleted).IsFalse();

        release.SetResult();
        await firstTask.WaitAsync(TimeSpan.FromSeconds(10));
        await secondTask.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task Persistent_lock_path_error_fails_instead_of_waiting_forever()
    {
        using var fixture = new TempDirectory();
        var dataRoot = Path.Combine(fixture.Root, "data");
        var lockPath = Path.Combine(dataRoot, ".migration", "locks", "P1.lock");
        Directory.CreateDirectory(lockPath);
        var runner = new PluginDataMigrationRunner(dataRoot);

        var migrationTask = runner.MigrateAsync("P1", new FakeMigration { CurrentDataVersion = 0 });
        var completed = await Task.WhenAny(migrationTask, Task.Delay(TimeSpan.FromSeconds(10)));
        await Assert.That(completed).IsEqualTo(migrationTask);
        await Assert.That(() => migrationTask).Throws<UnauthorizedAccessException>();
    }

    [Test]
    [NotInParallel]
    public async Task WebView2_user_data_uses_current_data_root()
    {
        using var fixture = new TempDirectory();
        var previous = Environment.GetEnvironmentVariable(LYBox.Plugin.Shared.LYBoxEnv.DataRootKey);
        try
        {
            Environment.SetEnvironmentVariable(LYBox.Plugin.Shared.LYBoxEnv.DataRootKey, fixture.Root);
            var directory = LYBox.Plugin.Shared.Web.WebPluginView.ResolveUserDataFolder();
            await Assert.That(Path.GetFullPath(directory)).IsEqualTo(Path.Combine(fixture.Root, "WebView2"));
            await Assert.That(Directory.Exists(directory)).IsTrue();
        }
        finally
        {
            Environment.SetEnvironmentVariable(LYBox.Plugin.Shared.LYBoxEnv.DataRootKey, previous);
        }
    }

    private static ApplicationPaths CreatePaths(TempDirectory fixture, string dataRoot)
        => ApplicationPaths.Resolve(new ApplicationPathProbe
        {
            AppBaseDirectory = Path.Combine(fixture.Root, "app"),
            UserDataRoot = Path.Combine(fixture.Root, "legacy-user"),
            DataRootOverride = dataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        });

    private enum MigrationFailureKind
    {
        InvalidDirectoryName,
        NewerVersion,
        TargetIsFile
    }

    private class FakeMigration : IPluginDataMigration
    {
        public string DataDirectoryName => DataDirectoryNameValue;
        public string DataDirectoryNameValue { get; init; } = "P1";
        public int CurrentDataVersion { get; init; }
        public bool Fail { get; set; }
        public string? FailMergeSource { get; set; }
        public List<int> Upgrades { get; } = [];
        public int MergeCalls { get; set; }

        public Task UpgradeDataAsync(string directory, int fromVersion, CancellationToken cancellationToken)
        {
            if (Fail)
                throw new InvalidOperationException("simulated failure");
            Upgrades.Add(fromVersion);
            File.WriteAllText(Path.Combine(directory, "state.txt"), $"v{fromVersion + 1}");
            return Task.CompletedTask;
        }

        public Task MergeDataAsync(string legacyDirectory, string currentDirectory, CancellationToken cancellationToken)
        {
            MergeCalls++;
            foreach (var file in Directory.GetFiles(legacyDirectory))
            {
                var name = Path.GetFileName(file);
                if (name == FailMergeSource)
                    throw new InvalidOperationException("simulated merge failure");
                File.Copy(file, Path.Combine(currentDirectory, name), overwrite: true);
            }
            return Task.CompletedTask;
        }
    }

    private sealed class BlockingMigration : IPluginDataMigration
    {
        private readonly TaskCompletionSource _started;
        private readonly TaskCompletionSource _release;

        public BlockingMigration(TaskCompletionSource started, TaskCompletionSource release)
        {
            _started = started;
            _release = release;
        }

        public string DataDirectoryName => "P1";
        public int CurrentDataVersion => 1;

        public async Task UpgradeDataAsync(string directory, int fromVersion, CancellationToken cancellationToken)
        {
            _started.SetResult();
            await _release.Task.WaitAsync(cancellationToken);
        }

        public Task MergeDataAsync(string legacyDirectory, string currentDirectory, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class FakePlugin : FakeMigration, IPlugin
    {
        public int InitializeCalls { get; private set; }
        public bool FailInitialization { get; init; }

        public Task InitializeAsync(IServiceCollection services)
        {
            InitializeCalls++;
            if (FailInitialization)
                throw new InvalidOperationException("simulated initialization failure");
            return Task.CompletedTask;
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "lybox-plugin-data-" + Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Root);

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch { }
        }
    }
}
