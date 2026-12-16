using LYBox.Plugin.Shared;

namespace LYBox.Layout.Core.Services;

/// <summary>
/// 宿主统一的可写数据路径解析结果。程序集探测目录保持不变，只有数据、日志和插件安装目录被重定向。
/// </summary>
public sealed class ApplicationPaths
{
    public const string PortableEnvironmentVariable = "LYBOX_PORTABLE";
    internal const string HostDataRootAppContextKey = LYBoxEnv.HostDataRootAppContextKey;
    internal const string LogsDirectoryAppContextKey = LYBoxEnv.LogsDirectoryAppContextKey;

    private static readonly object SyncRoot = new();
    private static ApplicationPaths? _current;

    private ApplicationPaths(
        string appBaseDirectory,
        string launcherRoot,
        string dataRoot,
        string logsDirectory,
        string pluginsDirectory,
        string userDataRoot,
        bool isPortableMode,
        string source,
        string? warning)
    {
        AppBaseDirectory = appBaseDirectory;
        LauncherRoot = launcherRoot;
        DataRoot = dataRoot;
        LogsDirectory = logsDirectory;
        PluginsDirectory = pluginsDirectory;
        UserDataRoot = userDataRoot;
        IsPortableMode = isPortableMode;
        Source = source;
        Warning = warning;
    }

    /// <summary>实际托管程序集所在目录（发布布局通常为启动器根目录下的 bin/）。</summary>
    public string AppBaseDirectory { get; }

    /// <summary>根启动器目录；开发输出时与 <see cref="AppBaseDirectory"/> 相同。</summary>
    public string LauncherRoot { get; }

    /// <summary>宿主共享数据根目录（appdata.db 与各插件数据目录）。</summary>
    public string DataRoot { get; }

    /// <summary>宿主与插件日志根目录。</summary>
    public string LogsDirectory { get; }

    /// <summary>可写的受管插件安装目录。</summary>
    public string PluginsDirectory { get; }

    /// <summary>平台用户数据目录，也是便携目录不可用时的回退位置。</summary>
    public string UserDataRoot { get; }

    /// <summary>当前是否实际使用便携/显式覆盖的数据根；回退到用户目录时为 false。</summary>
    public bool IsPortableMode { get; }

    /// <summary>data-root-environment、portable、user-data 或 test。</summary>
    public string Source { get; }

    /// <summary>默认便携目录不可写并发生回退时的警告。</summary>
    public string? Warning { get; }

    public static ApplicationPaths Current
    {
        get
        {
            lock (SyncRoot)
                return _current ??= Resolve(CreateProbe());
        }
    }

    /// <summary>在日志、数据库和插件加载之前解析并固定当前进程路径。</summary>
    public static ApplicationPaths Initialize(TextWriter? warningWriter = null)
    {
        lock (SyncRoot)
        {
            _current = Resolve(CreateProbe());
            PublishToAppContext(_current);
            if (!string.IsNullOrWhiteSpace(_current.Warning))
                warningWriter?.WriteLine($"[LYBox.Paths] {_current.Warning}");
            return _current;
        }
    }

    /// <summary>确保当前数据目录可创建；显式 LYBOX_DATA_ROOT 不可用时抛出可诊断异常。</summary>
    public static void EnsureDataDirectory()
    {
        var paths = Current;
        if (TryPrepareDirectory(paths.DataRoot))
            return;

        if (string.Equals(paths.Source, "data-root-environment", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"LYBOX_DATA_ROOT '{paths.DataRoot}' is not writable. Choose a writable directory or unset the variable.");

        if (paths.IsPortableMode)
            throw new InvalidOperationException($"Portable data directory '{paths.DataRoot}' is not writable.");

        throw new InvalidOperationException($"Application data directory '{paths.DataRoot}' is not writable.");
    }

    internal static ApplicationPaths Resolve(ApplicationPathProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);

        var appBase = Path.GetFullPath(probe.AppBaseDirectory);
        var userRoot = Path.GetFullPath(probe.UserDataRoot);
        var releaseLayout = probe.IsReleaseLayout ?? IsReleaseLayout(appBase, probe.ProcessPath);
        var launcherRoot = ResolveLauncherRoot(appBase, probe.ProcessPath, releaseLayout);
        var prepare = probe.DirectoryWritable ?? TryPrepareDirectory;

        string? warning = null;
        var envOverride = string.IsNullOrWhiteSpace(probe.DataRootOverride)
            ? null
            : Path.GetFullPath(probe.DataRootOverride.Trim());

        if (envOverride is not null)
        {
            if (!prepare(envOverride))
            {
                if (probe.AllowDataRootOverrideFallback)
                {
                    warning = $"LYBOX_DATA_ROOT '{envOverride}' is unavailable; using '{userRoot}' instead.";
                    return Create(appBase, launcherRoot, userRoot, userRoot, false, "user-data", warning);
                }

                throw new InvalidOperationException(
                    $"LYBOX_DATA_ROOT '{envOverride}' cannot be created or is not writable.");
            }

            return Create(appBase, launcherRoot, envOverride, userRoot, true, "data-root-environment", null);
        }

        var portableRequested = ParsePortableFlag(probe.PortableFlag) ?? releaseLayout;
        if (portableRequested)
        {
            var portableRoot = Path.Combine(launcherRoot, "data");
            if (prepare(portableRoot))
                return Create(appBase, launcherRoot, portableRoot, userRoot, true, "portable", null);

            warning = $"Portable data directory '{portableRoot}' is unavailable; using '{userRoot}' instead.";
        }

        return Create(appBase, launcherRoot, userRoot, userRoot, false, "user-data", warning);
    }

    internal static bool IsReleaseLayout(string appBaseDirectory, string? processPath)
    {
        try
        {
            var baseDirectory = new DirectoryInfo(Path.GetFullPath(appBaseDirectory));
            if (!string.Equals(baseDirectory.Name, "bin", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!File.Exists(Path.Combine(baseDirectory.FullName, "LYBox.Launcher.Desktop.dll")))
                return false;

            var root = baseDirectory.Parent?.FullName;
            if (root is null)
                return false;

            if (!string.IsNullOrEmpty(processPath))
            {
                var processDirectory = Path.GetDirectoryName(Path.GetFullPath(processPath));
                if (PathsEqual(processDirectory, root))
                    return true;
            }

            var extension = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
            return File.Exists(Path.Combine(root, "LYBox.Launcher.Desktop" + extension))
                || File.Exists(Path.Combine(root, "LYBox.Launcher.Console" + extension));
        }
        catch
        {
            return false;
        }
    }

    internal static string GetDefaultUserDataRoot()
    {
        var special = OperatingSystem.IsWindows()
            ? Environment.SpecialFolder.LocalApplicationData
            : Environment.SpecialFolder.ApplicationData;
        return Path.Combine(Environment.GetFolderPath(special), "LYBox");
    }

    internal static void ResetForTests()
    {
        lock (SyncRoot)
        {
            _current = null;
            AppContext.SetData(HostDataRootAppContextKey, null);
            AppContext.SetData(LogsDirectoryAppContextKey, null);
        }
    }

    private static ApplicationPaths Create(
        string appBase,
        string launcherRoot,
        string dataRoot,
        string userRoot,
        bool portable,
        string source,
        string? warning)
    {
        dataRoot = Path.GetFullPath(dataRoot);
        return new ApplicationPaths(
            appBase,
            launcherRoot,
            dataRoot,
            Path.Combine(dataRoot, WellKnownPaths.LogsSubDir),
            Path.Combine(dataRoot, "plugins"),
            Path.GetFullPath(userRoot),
            portable,
            source,
            warning);
    }

    private static string ResolveLauncherRoot(string appBase, string? processPath, bool releaseLayout)
    {
        if (!releaseLayout)
            return appBase;

        var parent = Directory.GetParent(appBase)?.FullName;
        if (parent is not null)
            return parent;

        if (!string.IsNullOrEmpty(processPath))
        {
            var processDirectory = Path.GetDirectoryName(Path.GetFullPath(processPath));
            if (!string.IsNullOrEmpty(processDirectory))
                return processDirectory;
        }

        return appBase;
    }

    private static bool? ParsePortableFlag(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        return raw.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "on" => true,
            "0" or "false" or "no" or "off" => false,
            _ => null
        };
    }

    private static bool TryPrepareDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            var probeFile = Path.Combine(path, $".lybox-write-{Guid.NewGuid():N}");
            using (var stream = new FileStream(probeFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.WriteByte(0);
            File.Delete(probeFile);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static ApplicationPathProbe CreateProbe() => new()
    {
        AppBaseDirectory = AppContext.BaseDirectory,
        ProcessPath = Environment.ProcessPath,
        DataRootOverride = LYBoxEnv.Get(LYBoxEnv.DataRootKey),
        PortableFlag = LYBoxEnv.Get(PortableEnvironmentVariable),
        UserDataRoot = GetDefaultUserDataRoot()
    };

    private static void PublishToAppContext(ApplicationPaths paths)
    {
        AppContext.SetData(HostDataRootAppContextKey, paths.DataRoot);
        AppContext.SetData(LogsDirectoryAppContextKey, paths.LogsDirectory);
    }

    private static bool PathsEqual(string? left, string? right)
        => string.Equals(left, right, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

internal sealed class ApplicationPathProbe
{
    public required string AppBaseDirectory { get; init; }
    public string? ProcessPath { get; init; }
    public string? DataRootOverride { get; init; }
    public string? PortableFlag { get; init; }
    public required string UserDataRoot { get; init; }
    public bool? IsReleaseLayout { get; init; }
    public Func<string, bool>? DirectoryWritable { get; init; }
    public bool AllowDataRootOverrideFallback { get; init; }
}
