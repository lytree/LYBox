using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LYBox.Layout.Core.Data;

namespace LYBox.Layout.Core.Services;

/// <summary>
/// 将旧版用户目录或程序目录中的宿主数据补缺合并到当前 <see cref="ApplicationPaths.DataRoot"/>。
/// 所有操作只复制、不移动、不删除来源；完成标记仅用于避免重复扫描。
/// </summary>
public sealed class ApplicationDataMigration
{
    private const string StateDirectoryName = ".migration";
    private const string StateFileName = "host-sources.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ApplicationPaths _paths;
    private readonly Action<string>? _log;

    public ApplicationDataMigration(ApplicationPaths? paths = null, Action<string>? log = null)
    {
        _paths = paths ?? ApplicationPaths.Current;
        _log = log;
    }

    public void Migrate()
    {
        Directory.CreateDirectory(_paths.DataRoot);
        PluginPathValidator.EnsureRegularPath(new DirectoryInfo(_paths.DataRoot));

        var sources = GetLegacyDataRoots()
            .Where(Directory.Exists)
            .Select(path => Path.GetFullPath(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => !PathsEqual(path, _paths.DataRoot)
                && !PluginPathValidator.IsWithinDirectory(_paths.DataRoot, path))
            .ToArray();
        if (sources.Length == 0)
            return;

        var state = ReadState();
        var migratedDatabases = new List<string>();
        var completedKeys = new List<string>();
        foreach (var source in sources)
        {
            var sourceKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
            if (state.CompletedSources.Contains(sourceKey))
                continue;

            var isProgramDirectory = IsProgramDataRoot(source);
            MigrateDirectory(source, _paths.DataRoot, isProgramDirectory, isProgramDirectory);
            var targetDatabase = Path.Combine(_paths.DataRoot, "appdata.db");
            foreach (var database in FindSourceDatabases(source))
            {
                if (!PathsEqual(database, targetDatabase)
                    && ApplicationDatabaseMigration.DatabaseExists(database))
                    migratedDatabases.Add(database);
            }
            completedKeys.Add(sourceKey);
            state.Sources[sourceKey] = source;
        }

        if (migratedDatabases.Count > 0)
        {
            ApplicationDatabaseMigration.Merge(
                Path.Combine(_paths.DataRoot, "appdata.db"),
                migratedDatabases,
                message => _log?.Invoke(message));
        }

        // 数据库合并成功后才记录来源完成；文件复制采用内容比较，崩溃后重跑安全。
        foreach (var key in completedKeys)
            state.CompletedSources.Add(key);
        if (completedKeys.Count > 0)
            WriteState(state);
    }

    /// <summary>
    /// 返回旧宿主根中属于指定插件的数据目录。来源只读，后续由插件迁移器复制、升级和合并。
    /// 不递归到当前 DataRoot；旧程序目录只接受明确的 config/Data 数据布局。
    /// </summary>
    internal IReadOnlyList<string> GetLegacyPluginDataDirectories(string pluginId, string? dataDirectoryName = null)
    {
        PluginPathValidator.ValidatePluginId(pluginId);
        var result = new List<string>();
        var directoryName = string.IsNullOrWhiteSpace(dataDirectoryName)
            ? pluginId
            : PluginDataMigrationRunner.ValidateDirectoryName(dataDirectoryName);
        var target = PluginPathValidator.GetDirectChildPath(_paths.DataRoot, directoryName, hostDataDirectory: true);
        var sourceRoots = GetLegacyDataRoots()
            .Append(_paths.DataRoot)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sourceRoots.Where(Directory.Exists))
        {
            var sourceFull = Path.GetFullPath(source);
            if (PathsEqual(sourceFull, _paths.DataRoot) && PathsEqual(directoryName, pluginId))
                continue;
            var isProgramDirectory = IsProgramDataRoot(sourceFull);
            var legacyNames = string.Equals(directoryName, pluginId, StringComparison.OrdinalIgnoreCase)
                ? new[] { directoryName }
                : new[] { directoryName, pluginId };
            var candidates = new List<string>();
            foreach (var legacyName in legacyNames)
            {
                candidates.Add(Path.Combine(sourceFull, legacyName));
                candidates.Add(Path.Combine(sourceFull, "config", legacyName));
                if (isProgramDirectory)
                    candidates.Add(Path.Combine(sourceFull, "Data", "config", legacyName));
            }

            foreach (var candidate in candidates)
            {
                if (!Directory.Exists(candidate))
                    continue;
                var full = Path.GetFullPath(candidate);
                PluginPathValidator.EnsureRegularPath(new DirectoryInfo(full));
                if (PathsEqual(full, target) || PathsEqual(full, _paths.DataRoot))
                    continue;
                // 默认目录不能把当前 DataRoot 当旧来源整体递归；自定义目录改名时，
                // 旧 PluginId 目录允许作为一次性合并来源，但新目标自身始终排除。
                if (PathsEqual(directoryName, pluginId)
                    && PluginPathValidator.IsWithinDirectory(_paths.DataRoot, full))
                    continue;
                if (result.Any(path => PathsEqual(path, full)))
                    continue;
                result.Add(full);
            }
        }
        return result;
    }

    public IReadOnlyList<string> GetLegacyDataRoots()
    {
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(_paths.UserDataRoot))
            roots.Add(_paths.UserDataRoot);

        // 旧版本曾把日志、appdata.db 和 plugins/ 放在实际程序集目录。
        if (!string.IsNullOrWhiteSpace(_paths.AppBaseDirectory))
            roots.Add(_paths.AppBaseDirectory);
        if (!string.IsNullOrWhiteSpace(_paths.LauncherRoot)
            && !PathsEqual(_paths.LauncherRoot, _paths.AppBaseDirectory))
            roots.Add(_paths.LauncherRoot);
        return roots;
    }

    private void MigrateDirectory(string source, string destination, bool programDirectory, bool knownDataOnly)
    {
        foreach (var file in EnumerateLegacyFiles(source))
        {
            var relative = Path.GetRelativePath(source, file);
            if (ShouldIgnoreFile(relative) || (knownDataOnly && !IsKnownProgramDataPath(relative)))
                continue;
            if (IsMigrationStatePath(relative))
                continue;
            PluginPathValidator.EnsureRegularPath(new FileInfo(file));
            var target = Path.Combine(destination, relative);

            // 防御符号链接目录：目标父目录必须仍位于 destination 内。
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
                PluginPathValidator.EnsureRegularPath(new DirectoryInfo(parent));
            }

            if (!File.Exists(target))
            {
                File.Copy(file, target);
                continue;
            }

            if (FilesEqual(file, target))
                continue;

            _log?.Invoke($"Skipping conflicting legacy file '{file}'; current '{target}' was preserved.");
        }
    }

    private bool IsProgramDataRoot(string source)
        => PathsEqual(source, _paths.AppBaseDirectory) || PathsEqual(source, _paths.LauncherRoot);

    private static IEnumerable<string> FindSourceDatabases(string source)
    {
        yield return Path.Combine(source, "appdata.db");
        yield return Path.Combine(source, "config", "Host", "appdata.db");
        yield return Path.Combine(source, "Data", "config", "Host", "appdata.db");
    }

    private IEnumerable<string> EnumerateLegacyFiles(string source)
    {
        var pending = new Stack<string>();
        pending.Push(source);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            PluginPathValidator.EnsureRegularPath(new DirectoryInfo(directory));
            foreach (var file in Directory.EnumerateFiles(directory))
                yield return file;

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                var name = Path.GetFileName(child);
                if (ShouldIgnoreDirectory(name) || IsMigrationStatePath(Path.GetRelativePath(source, child)))
                    continue;
                if (PathsEqual(child, _paths.DataRoot))
                    continue;
                PluginPathValidator.EnsureRegularPath(new DirectoryInfo(child));
                pending.Push(child);
            }
        }
    }

    private static bool IsKnownProgramDataPath(string relative)
    {
        var first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return first.Equals("plugins", StringComparison.OrdinalIgnoreCase)
            || first.Equals("config", StringComparison.OrdinalIgnoreCase)
            || first.Equals("Data", StringComparison.OrdinalIgnoreCase)
            || relative.Equals("appdata.db", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldIgnoreDirectory(string name)
        => name is "bin" or "obj" or ".git" or ".migration" or ".pending" or "WebView2"
            or "runtimes" or "ref" or "refs" or "shared" or "host" or "logs" or "cache" or "Cache"
            or "GPUCache" or "Code Cache" or "EBWebView";

    private static bool ShouldIgnoreFile(string relative)
    {
        var fileName = Path.GetFileName(relative);
        if (fileName.StartsWith(".lybox-write-", StringComparison.Ordinal))
            return true;
        if (fileName.EndsWith(".merge", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains(".merge-", StringComparison.OrdinalIgnoreCase))
            return true;
        if (fileName.Equals("appdata.db", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("appdata.db-", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private static bool IsMigrationStatePath(string relative)
        => relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part is ".migration" or ".previous" or ".staging");

    private MigrationState ReadState()
    {
        var path = GetStatePath();
        if (!File.Exists(path))
            return new MigrationState();
        try
        {
            return JsonSerializer.Deserialize<MigrationState>(File.ReadAllText(path), JsonOptions)
                ?? new MigrationState();
        }
        catch (JsonException)
        {
            _log?.Invoke("Ignoring malformed host migration state; content comparison makes retry safe.");
            return new MigrationState();
        }
    }

    private void WriteState(MigrationState state)
    {
        var path = GetStatePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }

    private string GetStatePath() => Path.Combine(_paths.DataRoot, StateDirectoryName, StateFileName);

    private static bool FilesEqual(string left, string right)
    {
        var leftInfo = new FileInfo(left);
        var rightInfo = new FileInfo(right);
        if (leftInfo.Length != rightInfo.Length)
            return false;

        using var leftStream = File.OpenRead(left);
        using var rightStream = File.OpenRead(right);
        var leftHash = SHA256.HashData(leftStream);
        var rightHash = SHA256.HashData(rightStream);
        return CryptographicOperations.FixedTimeEquals(leftHash, rightHash);
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private sealed class MigrationState
    {
        public HashSet<string> CompletedSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Sources { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
