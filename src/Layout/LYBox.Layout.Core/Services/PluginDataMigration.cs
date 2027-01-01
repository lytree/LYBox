using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LYBox.Plugin.Shared;

namespace LYBox.Layout.Core.Services;

/// <summary>
/// 在 staging 工作副本上执行插件数据升级，成功后才替换运行目录；失败保留 previous 副本以便重试。
/// </summary>
internal sealed class PluginDataMigrationRunner
{
    private const string MarkerFileName = ".lybox-data-version";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _dataRoot;
    private readonly Action<string>? _log;

    public PluginDataMigrationRunner(string? dataRoot = null, Action<string>? log = null)
    {
        _dataRoot = Path.GetFullPath(dataRoot ?? ApplicationPaths.Current.DataRoot);
        _log = log;
    }

    public Task MigrateAsync(
        string pluginId,
        IPluginDataMigration migration,
        string? legacyDataDirectory = null,
        CancellationToken cancellationToken = default)
        => MigrateAsync(
            pluginId,
            migration,
            legacyDataDirectory is null ? [] : [legacyDataDirectory],
            cancellationToken);

    public async Task MigrateAsync(
        string pluginId,
        IPluginDataMigration migration,
        IReadOnlyList<string> legacyDataDirectories,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(legacyDataDirectories);
        // DataDirectoryName 描述插件自有目录；LYBox 的标准数据目录以 pluginId 为准。
        await MigrateDirectoryAsync(pluginId, migration, null, legacyDataDirectories, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task MigrateDirectoryAsync(
        string pluginId,
        IPluginDataMigration migration,
        string? targetDataDirectory,
        string? legacyDataDirectory = null,
        CancellationToken cancellationToken = default)
        => MigrateDirectoryAsync(
            pluginId,
            migration,
            targetDataDirectory,
            legacyDataDirectory is null ? [] : [legacyDataDirectory],
            cancellationToken);

    public async Task MigrateDirectoryAsync(
        string pluginId,
        IPluginDataMigration migration,
        string? targetDataDirectory,
        IReadOnlyList<string> legacyDataDirectories,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(migration);
        PluginPathValidator.ValidateDataDirectoryName(pluginId);

        var directoryName = ValidateDirectoryName(migration.DataDirectoryName);
        var target = string.IsNullOrWhiteSpace(targetDataDirectory)
            ? PluginPathValidator.GetDirectChildPath(_dataRoot, directoryName, hostDataDirectory: true)
            : Path.GetFullPath(targetDataDirectory);
        if (!PluginPathValidator.IsWithinDirectory(_dataRoot, target))
            throw new ArgumentException("Plugin data directory must be inside the host data root.", nameof(targetDataDirectory));
        PluginPathValidator.EnsureRegularPath(new DirectoryInfo(_dataRoot));
        Directory.CreateDirectory(_dataRoot);
        if (File.Exists(target))
            throw new IOException($"Plugin data path '{target}' is a file, not a directory.");
        if (Directory.Exists(target))
            PluginPathValidator.EnsureRegularPath(new DirectoryInfo(target));

        var currentVersion = migration.CurrentDataVersion;
        if (currentVersion < 0)
            throw new ArgumentOutOfRangeException(nameof(migration), "CurrentDataVersion must be non-negative.");

        var unversioned = migration.UnversionedDataVersion;
        if (unversioned < 0 || unversioned > currentVersion)
            throw new ArgumentOutOfRangeException(nameof(migration), "UnversionedDataVersion must be between 0 and CurrentDataVersion.");

        Directory.CreateDirectory(_dataRoot);
        var lockDirectory = Path.Combine(_dataRoot, ".migration", "locks");
        Directory.CreateDirectory(lockDirectory);
        var lockPath = Path.Combine(lockDirectory, $"{SanitizeToken(pluginId)}.lock");
        using var migrationLock = await AcquirePluginLockAsync(lockPath, cancellationToken).ConfigureAwait(false);
        RecoverPendingCommit(pluginId, target);

        var marker = ReadMarker(target, pluginId);
        if (marker is not null && marker.Version > currentVersion)
        {
            throw new InvalidDataException(
                $"Plugin '{pluginId}' data version {marker.Version} is newer than supported version {currentVersion}; refusing to downgrade.");
        }

        var mergedLegacySources = new HashSet<string>(
            marker?.MergedLegacySources ?? [],
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var pendingLegacyDirectories = NormalizeLegacyDirectories(
            pluginId,
            legacyDataDirectories,
            target,
            mergedLegacySources);

        var staging = Path.Combine(_dataRoot, $".migration-{SanitizeToken(pluginId)}-{Guid.NewGuid():N}");
        var previous = Path.Combine(_dataRoot, $".previous-{SanitizeToken(pluginId)}-{Guid.NewGuid():N}");
        var legacyStagingRoot = Path.Combine(_dataRoot, $".legacy-{SanitizeToken(pluginId)}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        var preserveStaging = false;

        try
        {
            if (Directory.Exists(target))
                CopyDirectory(target, staging, overwrite: false);

            var initialVersion = marker?.Version ?? (DirectoryHasData(target) ? unversioned : currentVersion);
            for (var version = initialVersion; version < currentVersion; version++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await migration.UpgradeDataAsync(staging, version, cancellationToken).ConfigureAwait(false);
            }

            Directory.CreateDirectory(legacyStagingRoot);
            foreach (var legacyFull in pendingLegacyDirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var legacyStaging = Path.Combine(legacyStagingRoot, Guid.NewGuid().ToString("N"));
                CopyDirectory(legacyFull, legacyStaging, overwrite: false);
                var legacyVersion = ReadMarker(legacyFull, pluginId)?.Version
                    ?? (DirectoryHasData(legacyFull) ? unversioned : currentVersion);
                if (legacyVersion > currentVersion)
                    throw new InvalidDataException($"Legacy data for plugin '{pluginId}' is newer than supported.");
                for (var version = legacyVersion; version < currentVersion; version++)
                    await migration.UpgradeDataAsync(legacyStaging, version, cancellationToken).ConfigureAwait(false);
                await migration.MergeDataAsync(legacyStaging, staging, cancellationToken).ConfigureAwait(false);
                mergedLegacySources.Add(GetSourceKey(legacyFull));
            }

            WriteMarker(staging, pluginId, currentVersion, mergedLegacySources);
            var transaction = new PendingCommit
            {
                PluginId = pluginId,
                Target = target,
                Staging = staging,
                Previous = previous,
                TargetExisted = Directory.Exists(target)
            };
            WritePendingCommit(pluginId, transaction);

            if (Directory.Exists(target))
                Directory.Move(target, previous);
            try
            {
                Directory.Move(staging, target);
            }
            catch
            {
                if (Directory.Exists(previous) && !Directory.Exists(target))
                {
                    try
                    {
                        Directory.Move(previous, target);
                        ClearPendingCommit(pluginId);
                    }
                    catch
                    {
                        preserveStaging = true;
                        throw;
                    }
                }
                else
                {
                    preserveStaging = true;
                }

                throw;
            }

            ClearPendingCommit(pluginId);
            TryDeleteDirectory(previous);
            _log?.Invoke($"Plugin '{pluginId}' data migrated to version {currentVersion}.");
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Plugin '{pluginId}' data migration failed: {ex.Message}");
            throw new InvalidDataException(
                $"Data migration failed for plugin '{pluginId}' (supported version {currentVersion}); original data was preserved.",
                ex);
        }
        finally
        {
            if (!preserveStaging)
                TryDeleteDirectory(staging);
            TryDeleteDirectory(legacyStagingRoot);
        }
    }

    private static async Task<FileStream> AcquirePluginLockAsync(string lockPath, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.Asynchronous);
            }
            catch (IOException ex) when (IsLockContention(ex))
            {
                await Task.Delay(75, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static bool IsLockContention(IOException exception)
    {
        const int errorSharingViolation = 32;
        const int errorLockViolation = 33;
        const int errorFileLockedUnix = 11; // EAGAIN， flock/fcntl 占用。
        var error = exception.HResult & 0xFFFF;
        return error is errorSharingViolation or errorLockViolation or errorFileLockedUnix;
    }

    private string GetPendingCommitPath(string pluginId)
        => Path.Combine(_dataRoot, ".migration", $"plugin-{SanitizeToken(pluginId)}-commit.json");

    private void WritePendingCommit(string pluginId, PendingCommit transaction)
    {
        var path = GetPendingCommitPath(pluginId);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(transaction, JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }

    private void ClearPendingCommit(string pluginId)
    {
        var path = GetPendingCommitPath(pluginId);
        if (File.Exists(path))
            File.Delete(path);
    }

    private void RecoverPendingCommit(string pluginId, string target)
    {
        var path = GetPendingCommitPath(pluginId);
        if (!File.Exists(path))
            return;

        PendingCommit? transaction;
        try
        {
            transaction = JsonSerializer.Deserialize<PendingCommit>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Pending plugin data migration journal is malformed; manual recovery is required.", ex);
        }

        if (transaction is null || !string.Equals(transaction.PluginId, pluginId, StringComparison.Ordinal)
            || !PathsEqual(transaction.Target, target))
            return;

        var staging = Path.GetFullPath(transaction.Staging);
        var previous = Path.GetFullPath(transaction.Previous);
        if (!IsOwnedTemporaryPath(staging, pluginId, ".migration-")
            || !IsOwnedTemporaryPath(previous, pluginId, ".previous-"))
            throw new InvalidDataException("Pending plugin data migration journal contains paths outside the owned data root.");

        if (Directory.Exists(staging))
        {
            if (Directory.Exists(target) && Directory.Exists(previous))
                throw new IOException("Target, previous and staged replacement all exist after a migration crash; manual recovery is required.");

            if (!Directory.Exists(target))
            {
                Directory.Move(staging, target);
                if (Directory.Exists(previous))
                    TryDeleteDirectory(previous);
            }
            else if (Directory.Exists(previous) || transaction.TargetExisted)
            {
                // 日志已写入但尚未移动 target：原目录仍是唯一有效数据，暂存只是副本。
                TryDeleteDirectory(staging);
            }
            else
            {
                // 首次创建时 target→previous 不会发生；若 target 与 staging 同时存在，
                // 可能是改名后的残留副本。保留两者，禁止自动删除唯一数据。
                throw new IOException("Both target and staged first-time data exist after a migration crash; manual recovery is required.");
            }
        }
        else if (!Directory.Exists(target))
        {
            if (!Directory.Exists(previous))
                throw new IOException("Migration journal exists but target, staging and previous data are all missing; manual recovery is required.");
            Directory.Move(previous, target);
        }
        else if (Directory.Exists(previous))
        {
            // staging 已改名为 target，说明替换已经提交；旧目录仅为备份。
            TryDeleteDirectory(previous);
        }

        ClearPendingCommit(pluginId);
    }

    private bool IsOwnedTemporaryPath(string path, string pluginId, string prefix)
    {
        var expectedPrefix = prefix + SanitizeToken(pluginId) + "-";
        return PluginPathValidator.IsWithinDirectory(_dataRoot, path)
            && Path.GetFileName(path).StartsWith(expectedPrefix, StringComparison.Ordinal);
    }

    private sealed class PendingCommit
    {
        public string PluginId { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
        public string Staging { get; set; } = string.Empty;
        public string Previous { get; set; } = string.Empty;
        public bool TargetExisted { get; set; }
    }

    private IReadOnlyList<string> NormalizeLegacyDirectories(
        string pluginId,
        IReadOnlyList<string> legacyDataDirectories,
        string target,
        HashSet<string> mergedSources)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var source in legacyDataDirectories)
        {
            if (string.IsNullOrWhiteSpace(source) || !Directory.Exists(source))
                continue;
            var full = Path.GetFullPath(source);
            PluginPathValidator.EnsureRegularPath(new DirectoryInfo(full));
            if (PathsEqual(full, target))
                continue;
            var directChildName = Path.GetFileName(Path.TrimEndingDirectorySeparator(full));
            var isOwnedLegacyDirectory = PathsEqual(Path.GetDirectoryName(full) ?? string.Empty, _dataRoot)
                && string.Equals(directChildName, pluginId, StringComparison.OrdinalIgnoreCase);
            if (!isOwnedLegacyDirectory && PluginPathValidator.IsWithinDirectory(_dataRoot, full))
                continue;
            if (!seen.Add(full) || mergedSources.Contains(GetSourceKey(full)))
                continue;
            if (IsFullyPresentInTarget(full, target))
            {
                // 宿主文件迁移已逐字节复制全部来源内容；无需再让插件合并旧快照。
                mergedSources.Add(GetSourceKey(full));
                continue;
            }
            result.Add(full);
        }
        return result;
    }

    private static bool IsFullyPresentInTarget(string legacyDirectory, string targetDirectory)
    {
        if (!Directory.Exists(targetDirectory))
            return false;
        foreach (var sourceFile in Directory.EnumerateFiles(legacyDirectory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(legacyDirectory, sourceFile);
            if (Path.GetFileName(relative).Equals(MarkerFileName, StringComparison.Ordinal))
                continue;
            PluginPathValidator.EnsureRegularPath(new FileInfo(sourceFile));
            var targetFile = Path.Combine(targetDirectory, relative);
            if (!File.Exists(targetFile) || !FilesEqual(sourceFile, targetFile))
                return false;
        }
        return true;
    }

    private static bool FilesEqual(string left, string right)
    {
        var leftInfo = new FileInfo(left);
        var rightInfo = new FileInfo(right);
        if (leftInfo.Length != rightInfo.Length)
            return false;
        using var leftStream = File.OpenRead(left);
        using var rightStream = File.OpenRead(right);
        return CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(leftStream),
            SHA256.HashData(rightStream));
    }

    private static string GetSourceKey(string fullPath)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath)));

    internal static string ValidateDirectoryName(string? name)
    {
        PluginPathValidator.ValidateDataDirectoryName(name!, nameof(name));
        return name;
    }

    private static bool DirectoryHasData(string directory)
        => Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any();

    private static DataVersionMarker? ReadMarker(string directory, string expectedPluginId)
    {
        var path = Path.Combine(directory, MarkerFileName);
        if (!File.Exists(path))
            return null;
        try
        {
            var marker = JsonSerializer.Deserialize<DataVersionMarker>(File.ReadAllText(path), JsonOptions);
            if (marker is null || string.IsNullOrWhiteSpace(marker.PluginId))
                throw new InvalidDataException("Plugin data version marker is invalid.");
            if (!string.Equals(marker.PluginId, expectedPluginId, StringComparison.Ordinal))
                throw new InvalidDataException(
                    $"Data directory '{directory}' belongs to plugin '{marker.PluginId}', not '{expectedPluginId}'.");
            if (marker.Version < 0)
                throw new InvalidDataException("Plugin data version cannot be negative.");
            return marker;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Plugin data version marker '{path}' is malformed.", ex);
        }
    }

    private static void WriteMarker(
        string directory,
        string pluginId,
        int version,
        IEnumerable<string>? mergedLegacySources = null)
        => File.WriteAllText(
            Path.Combine(directory, MarkerFileName),
            JsonSerializer.Serialize(new DataVersionMarker
            {
                PluginId = pluginId,
                Version = version,
                MergedLegacySources = mergedLegacySources?.ToArray() ?? []
            }, JsonOptions));

    private static void CopyDirectory(string source, string destination, bool overwrite)
    {
        PluginPathValidator.EnsureRegularPath(new DirectoryInfo(source));
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            PluginPathValidator.EnsureRegularPath(new DirectoryInfo(directory));
            var relative = Path.GetRelativePath(source, directory);
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            PluginPathValidator.EnsureRegularPath(new FileInfo(file));
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            File.Copy(file, target, overwrite);
        }
    }

    private static string SanitizeToken(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // 保留临时目录供诊断，不覆盖迁移结果。
        }
    }

    private sealed class DataVersionMarker
    {
        public string PluginId { get; set; } = string.Empty;
        public int Version { get; set; }
        public string[] MergedLegacySources { get; set; } = [];
    }
}
