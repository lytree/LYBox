using LYBox.Plugin.Shared.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LYBox.Layout.Core.Data;

/// <summary>
/// 在正式 EF Core 迁移前，把旧数据库的设置合并到当前库。所有源库先在线备份，绝不直接移动或删除。
/// </summary>
internal static class ApplicationDatabaseMigration
{
    private static readonly string[] SidecarSuffixes = ["-wal", "-shm", "-journal"];

    public static void Merge(
        string targetPath,
        IReadOnlyList<string> sourcePaths,
        Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var sources = sourcePaths
            .Where(path => File.Exists(path) && !PathsEqual(path, targetPath))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (sources.Length == 0)
            return;

        var targetDirectory = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        if (!string.IsNullOrEmpty(targetDirectory))
            Directory.CreateDirectory(targetDirectory);

        var merged = new Dictionary<string, SettingItem>(StringComparer.Ordinal);

        // 目标库也参与合并，确保它与旧库按最近写入时间决定同 Key 的胜者。
        var databases = File.Exists(targetPath) ? sources.Append(targetPath) : sources;
        foreach (var databasePath in databases.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(GetLastWriteTime))
        {
            var temporaryPath = targetPath + $".merge-{Guid.NewGuid():N}";
            try
            {
                BackupDatabase(databasePath, temporaryPath);
                using var snapshot = OpenContext(temporaryPath);
                EnsureCompatible(snapshot, databasePath);
                snapshot.Database.Migrate();

                foreach (var setting in snapshot.Settings.AsNoTracking())
                {
                    if (string.IsNullOrWhiteSpace(setting.Key))
                        continue;
                    merged[setting.Key] = CloneForMerge(setting);
                }
            }
            finally
            {
                DeleteDatabaseFiles(temporaryPath);
            }
        }

        using (var target = OpenContext(targetPath))
        {
            EnsureCompatible(target, targetPath);
            target.Database.Migrate();
            using var transaction = target.Database.BeginTransaction();
            var existing = target.Settings.ToDictionary(setting => setting.Key, StringComparer.Ordinal);

            foreach (var setting in merged.Values)
            {
                if (existing.TryGetValue(setting.Key, out var current))
                {
                    // 相同 Key 已按数据库写入时间选胜者；保留目标主键与导航字段。
                    setting.Id = current.Id;
                    target.Entry(current).CurrentValues.SetValues(setting);
                }
                else
                {
                    setting.Id = 0;
                    target.Settings.Add(setting);
                }
            }

            target.SaveChanges();
            transaction.Commit();
        }

        foreach (var source in sources)
            log?.Invoke($"Merged legacy settings database '{source}' (kept in place for rollback).");
    }

    public static bool DatabaseExists(string path)
        => File.Exists(path) || SidecarSuffixes.Any(suffix => File.Exists(path + suffix));

    private static SettingItem CloneForMerge(SettingItem source) => new()
    {
        Key = source.Key,
        DisplayName = source.DisplayName,
        Description = source.Description,
        GroupName = source.GroupName,
        GroupOrder = source.GroupOrder,
        ItemOrder = source.ItemOrder,
        SettingType = source.SettingType,
        RawValue = source.RawValue,
        OptionsJson = source.OptionsJson,
        PluginId = source.PluginId,
        DefaultValue = source.DefaultValue,
        PlaceholderText = source.PlaceholderText,
        IsFolder = source.IsFolder
    };

    private static void EnsureCompatible(AppDbContext context, string path)
    {
        var applied = context.Database.GetAppliedMigrations().ToArray();
        var supported = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var newer = applied.Where(migration => !supported.Contains(migration)).ToArray();
        if (newer.Length > 0)
        {
            throw new InvalidDataException(
                $"Database '{path}' was created by a newer LYBox version (unsupported migrations: {string.Join(", ", newer)}). " +
                "Upgrade LYBox before migrating; the source file was not modified.");
        }
    }

    private static AppDbContext OpenContext(string path) => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(CreateConnectionString(path, SqliteOpenMode.ReadWriteCreate))
            .Options);

    private static string CreateConnectionString(string path, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            ForeignKeys = true
        }.ToString();

    private static void BackupDatabase(string source, string target)
    {
        var sourceFull = Path.GetFullPath(source);
        var targetFull = Path.GetFullPath(target);
        if (PathsEqual(sourceFull, targetFull))
            throw new InvalidOperationException("Migration source and backup must be different files.");

        using var input = new SqliteConnection(CreateConnectionString(sourceFull, SqliteOpenMode.ReadOnly));
        using var output = new SqliteConnection(CreateConnectionString(targetFull, SqliteOpenMode.ReadWriteCreate));
        input.Open();
        output.Open();
        input.BackupDatabase(output);
    }

    private static DateTime GetLastWriteTime(string path)
    {
        var latest = File.GetLastWriteTimeUtc(path);
        foreach (var suffix in SidecarSuffixes)
        {
            if (!File.Exists(path + suffix))
                continue;
            var time = File.GetLastWriteTimeUtc(path + suffix);
            if (time > latest)
                latest = time;
        }
        return latest;
    }

    private static void DeleteDatabaseFiles(string path)
    {
        TryDelete(path);
        foreach (var suffix in SidecarSuffixes)
            TryDelete(path + suffix);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 本次临时备份清理失败不应覆盖原始迁移异常；文件位于目标目录并使用 .merge- 标记。
        }
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(
            Path.GetFullPath(left),
            Path.GetFullPath(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
