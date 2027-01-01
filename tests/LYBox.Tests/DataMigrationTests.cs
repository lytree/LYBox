using LYBox.Layout.Core.Data;
using LYBox.Layout.Core.Services;
using LYBox.Plugin.Shared.Models;
using Microsoft.EntityFrameworkCore;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests;

public sealed class DataMigrationTests
{
    [Test]
    public async Task File_migration_fills_missing_files_preserves_conflicts_and_is_reentrant()
    {
        using var fixture = new TempDirectories();
        var userRoot = fixture.CreateDirectory("legacy-user");
        var dataRoot = fixture.CreateDirectory("portable-data");
        File.WriteAllText(Path.Combine(userRoot, "plugin.dat"), "legacy");
        Directory.CreateDirectory(Path.Combine(userRoot, "plugins", "P1"));
        File.WriteAllText(Path.Combine(userRoot, "plugins", "P1", "plugin.json"), "{\"id\":\"P1\"}");
        File.WriteAllText(Path.Combine(dataRoot, "plugin.dat"), "current");

        var paths = CreatePaths(dataRoot, userRoot);
        var warnings = new List<string>();
        var migration = new ApplicationDataMigration(paths, warnings.Add);
        migration.Migrate();
        migration.Migrate();

        await Assert.That(File.ReadAllText(Path.Combine(dataRoot, "plugin.dat"))).IsEqualTo("current");
        await Assert.That(File.ReadAllText(Path.Combine(dataRoot, "plugins", "P1", "plugin.json")))
            .IsEqualTo("{\"id\":\"P1\"}");
        await Assert.That(warnings.Any(message => message.Contains("conflicting legacy file"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(userRoot, "plugin.dat"))).IsTrue();
    }

    [Test]
    public async Task Program_directory_migration_does_not_copy_host_binaries()
    {
        using var fixture = new TempDirectories();
        var appBase = fixture.CreateDirectory("bin");
        var dataRoot = fixture.CreateDirectory("data");
        File.WriteAllText(Path.Combine(appBase, "LYBox.Launcher.Desktop.dll"), "host");
        File.WriteAllText(Path.Combine(appBase, "hostfxr.dll"), "runtime");
        Directory.CreateDirectory(Path.Combine(appBase, "config"));
        File.WriteAllText(Path.Combine(appBase, "config", "settings.json"), "{}");

        var paths = CreatePaths(dataRoot, fixture.CreateDirectory("user"), appBase);
        new ApplicationDataMigration(paths).Migrate();

        await Assert.That(File.Exists(Path.Combine(dataRoot, "LYBox.Launcher.Desktop.dll"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(dataRoot, "hostfxr.dll"))).IsFalse();
        await Assert.That(File.ReadAllText(Path.Combine(dataRoot, "config", "settings.json"))).IsEqualTo("{}");
    }

    [Test]
    public async Task Database_merge_combines_settings_and_preserves_source()
    {
        using var fixture = new TempDirectories();
        var dataRoot = fixture.CreateDirectory("data");
        var sourcePath = Path.Combine(fixture.CreateDirectory("legacy"), "appdata.db");
        var targetPath = Path.Combine(dataRoot, "appdata.db");

        await CreateDatabaseAsync(sourcePath,
            new SettingItem { Key = "shared", DisplayName = "Legacy", GroupName = "General", RawValue = "old" },
            new SettingItem { Key = "legacy-only", DisplayName = "Legacy only", GroupName = "General", RawValue = "yes" });
        await Task.Delay(30);
        await CreateDatabaseAsync(targetPath,
            new SettingItem { Key = "shared", DisplayName = "Current", GroupName = "General", RawValue = "new" },
            new SettingItem { Key = "current-only", DisplayName = "Current only", GroupName = "General", RawValue = "yes" });

        ApplicationDatabaseMigration.Merge(targetPath, [sourcePath]);
        ApplicationDatabaseMigration.Merge(targetPath, [sourcePath]);

        await using var context = CreateContext(targetPath);
        var settings = await context.Settings.OrderBy(setting => setting.Key).ToListAsync();
        await Assert.That(settings.Count).IsEqualTo(3);
        await Assert.That(settings.Count(setting => setting.Key == "shared")).IsEqualTo(1);
        await Assert.That(settings.Single(setting => setting.Key == "shared").RawValue).IsEqualTo("new");
        await Assert.That(File.Exists(sourcePath)).IsTrue();
    }

    [Test]
    public async Task Open_wal_database_is_backed_up_without_moving_sidecars()
    {
        using var fixture = new TempDirectories();
        var sourcePath = Path.Combine(fixture.CreateDirectory("legacy"), "appdata.db");
        var targetPath = Path.Combine(fixture.CreateDirectory("data"), "appdata.db");

        await using var sourceConnection = new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={sourcePath};Pooling=False");
        await sourceConnection.OpenAsync();
        await using (var walCommand = sourceConnection.CreateCommand())
        {
            walCommand.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;";
            await walCommand.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(sourceConnection)
            .Options;
        await using var sourceContext = new AppDbContext(options);
        await sourceContext.Database.MigrateAsync();
        sourceContext.Settings.Add(new SettingItem
        {
            Key = "wal-setting",
            DisplayName = "WAL",
            GroupName = "General",
            RawValue = "committed"
        });
        await sourceContext.SaveChangesAsync();

        ApplicationDatabaseMigration.Merge(targetPath, [sourcePath]);

        await using var targetContext = CreateContext(targetPath);
        var setting = await targetContext.Settings.SingleAsync(item => item.Key == "wal-setting");
        await Assert.That(setting.RawValue).IsEqualTo("committed");
        await Assert.That(File.Exists(sourcePath)).IsTrue();
        await Assert.That(File.Exists(sourcePath + "-wal")).IsTrue();
    }

    [Test]
    public async Task Newer_source_database_value_overrides_older_target_value()
    {
        using var fixture = new TempDirectories();
        var dataRoot = fixture.CreateDirectory("data");
        var sourcePath = Path.Combine(fixture.CreateDirectory("legacy"), "appdata.db");
        var targetPath = Path.Combine(dataRoot, "appdata.db");
        await CreateDatabaseAsync(sourcePath,
            new SettingItem { Key = "shared", DisplayName = "Source newer", GroupName = "General", RawValue = "from-source" });
        await CreateDatabaseAsync(targetPath,
            new SettingItem { Key = "shared", DisplayName = "Target older", GroupName = "General", RawValue = "from-target" });
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(targetPath, now.AddMinutes(-10));
        File.SetLastWriteTimeUtc(sourcePath, now);

        ApplicationDatabaseMigration.Merge(targetPath, [sourcePath]);

        await using var context = CreateContext(targetPath);
        var setting = await context.Settings.SingleAsync(item => item.Key == "shared");
        await Assert.That(setting.RawValue).IsEqualTo("from-source");
        await Assert.That(File.Exists(sourcePath)).IsTrue();
    }

    [Test]
    public async Task Newer_database_is_rejected_without_changing_source()
    {
        using var fixture = new TempDirectories();
        var sourcePath = Path.Combine(fixture.CreateDirectory("legacy"), "appdata.db");
        var targetPath = Path.Combine(fixture.CreateDirectory("data"), "appdata.db");
        await CreateDatabaseAsync(sourcePath);
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={sourcePath};Pooling=False"))
        {
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('99999999999999.FutureMigration', '99.0.0');";
            await command.ExecuteNonQueryAsync();
        }

        var before = await File.ReadAllBytesAsync(sourcePath);
        await Assert.That(() => ApplicationDatabaseMigration.Merge(targetPath, [sourcePath]))
            .Throws<InvalidDataException>();
        var after = await File.ReadAllBytesAsync(sourcePath);
        await Assert.That(after.SequenceEqual(before)).IsTrue();
        await Assert.That(File.Exists(targetPath)).IsFalse();
    }

    [Test]
    public async Task Current_database_is_never_merged_as_legacy_source()
    {
        using var fixture = new TempDirectories();
        var dataRoot = fixture.CreateDirectory("data");
        var targetPath = Path.Combine(dataRoot, "appdata.db");
        await CreateDatabaseAsync(targetPath,
            new SettingItem { Key = "current", DisplayName = "Current", GroupName = "General", RawValue = "yes" });

        var paths = CreatePaths(dataRoot, dataRoot);
        new ApplicationDataMigration(paths).Migrate();

        await using var context = CreateContext(targetPath);
        await Assert.That(await context.Settings.CountAsync()).IsEqualTo(1);
        await Assert.That(await context.Settings.SingleAsync(item => item.Key == "current")).IsNotNull();
        await Assert.That(Directory.GetFiles(dataRoot, "*.merge-*", SearchOption.AllDirectories)).IsEmpty();
    }

    [Test]
    public async Task Nested_custom_data_root_is_not_recursively_migrated()
    {
        using var fixture = new TempDirectories();
        var userRoot = fixture.CreateDirectory("user");
        var dataRoot = Path.Combine(userRoot, "custom-data");
        Directory.CreateDirectory(dataRoot);
        File.WriteAllText(Path.Combine(userRoot, "legacy.txt"), "legacy");
        File.WriteAllText(Path.Combine(dataRoot, "current.txt"), "current");

        var paths = CreatePaths(dataRoot, userRoot);
        new ApplicationDataMigration(paths).Migrate();

        await Assert.That(File.ReadAllText(Path.Combine(dataRoot, "legacy.txt"))).IsEqualTo("legacy");
        await Assert.That(File.Exists(Path.Combine(dataRoot, "custom-data", "current.txt"))).IsFalse();
    }

    private static ApplicationPaths CreatePaths(string dataRoot, string userRoot, string? appBase = null)
    {
        var probe = new ApplicationPathProbe
        {
            AppBaseDirectory = appBase ?? dataRoot,
            UserDataRoot = userRoot,
            DataRootOverride = dataRoot,
            IsReleaseLayout = false,
            DirectoryWritable = _ => true
        };
        return ApplicationPaths.Resolve(probe);
    }

    private static async Task CreateDatabaseAsync(string path, params SettingItem[] settings)
    {
        await using var context = CreateContext(path);
        await context.Database.MigrateAsync();
        context.Settings.AddRange(settings);
        await context.SaveChangesAsync();
    }

    private static AppDbContext CreateContext(string path) => new(
        new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options);

    private sealed class TempDirectories : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "lybox-tests-" + Guid.NewGuid().ToString("N"));

        public string CreateDirectory(string name)
        {
            var path = Path.Combine(_root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }
    }
}
