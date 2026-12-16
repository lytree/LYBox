using LYBox.Layout.Core.Services;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests;

public sealed class ApplicationPathsTests
{
    [Test]
    public async Task Development_layout_uses_user_data_by_default()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var probe = CreateProbe(Path.Combine(root, "bin", "Debug", "net10.0"), release: false);

        var paths = ApplicationPaths.Resolve(probe);

        await Assert.That(paths.DataRoot).IsEqualTo(probe.UserDataRoot);
        await Assert.That(paths.IsPortableMode).IsFalse();
        await Assert.That(paths.PluginsDirectory).IsEqualTo(Path.Combine(probe.UserDataRoot, "plugins"));
        await Assert.That(paths.LogsDirectory).IsEqualTo(Path.Combine(probe.UserDataRoot, "logs"));
    }

    [Test]
    public async Task Release_layout_defaults_to_portable_data_and_root_launcher()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var appBase = Path.Combine(root, "bin");
        var probe = CreateProbe(appBase, release: true, processPath: Path.Combine(root, "LYBox.Launcher.Console.exe"));

        var paths = ApplicationPaths.Resolve(probe);

        await Assert.That(paths.LauncherRoot).IsEqualTo(root);
        await Assert.That(paths.DataRoot).IsEqualTo(Path.Combine(root, "data"));
        await Assert.That(paths.PluginsDirectory).IsEqualTo(Path.Combine(root, "data", "plugins"));
        await Assert.That(paths.IsPortableMode).IsTrue();
        await Assert.That(paths.Source).IsEqualTo("portable");
    }

    [Test]
    public async Task Explicit_data_root_has_highest_priority_even_when_portable_disabled()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var overrideRoot = Path.Combine(root, "custom-data");
        var probe = CreateProbe(Path.Combine(root, "bin"), release: true, dataRoot: overrideRoot, portableFlag: "0");

        var paths = ApplicationPaths.Resolve(probe);

        await Assert.That(paths.DataRoot).IsEqualTo(overrideRoot);
        await Assert.That(paths.Source).IsEqualTo("data-root-environment");
    }

    [Test]
    public async Task Portable_flag_can_enable_portable_mode_in_development()
    {
        var appBase = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var probe = CreateProbe(appBase, release: false, portableFlag: "true");

        var paths = ApplicationPaths.Resolve(probe);

        await Assert.That(paths.DataRoot).IsEqualTo(Path.Combine(appBase, "data"));
        await Assert.That(paths.IsPortableMode).IsTrue();
    }

    [Test]
    public async Task Unavailable_default_portable_directory_falls_back_to_user_data()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var probe = CreateProbe(
            Path.Combine(root, "bin"),
            release: true,
            writable: path => !string.Equals(path, Path.Combine(root, "data"), StringComparison.Ordinal));

        var paths = ApplicationPaths.Resolve(probe);

        await Assert.That(paths.DataRoot).IsEqualTo(probe.UserDataRoot);
        await Assert.That(paths.IsPortableMode).IsFalse();
        await Assert.That(paths.Warning).IsNotNull();
    }

    [Test]
    public async Task Unavailable_explicit_data_root_throws_instead_of_silently_relocating()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var overrideRoot = Path.Combine(root, "explicit");
        var probe = CreateProbe(root, release: false, dataRoot: overrideRoot, writable: _ => false);

        await Assert.That(() => ApplicationPaths.Resolve(probe)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Unavailable_explicit_data_root_can_fall_back_to_user_data_when_allowed()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var overrideRoot = Path.Combine(root, "explicit");
        var probe = CreateProbe(
            root,
            release: false,
            dataRoot: overrideRoot,
            writable: _ => false,
            allowFallback: true);

        var paths = ApplicationPaths.Resolve(probe);

        await Assert.That(paths.DataRoot).IsEqualTo(probe.UserDataRoot);
        await Assert.That(paths.IsPortableMode).IsFalse();
        await Assert.That(paths.Source).IsEqualTo("user-data");
        await Assert.That(paths.Warning).IsNotNull();
    }

    [Test]
    public async Task Portable_flag_accepts_all_documented_boolean_variants()
    {
        var devBase = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        foreach (var flag in new[] { "1", "true", "yes", "on", " TRUE " })
        {
            var paths = ApplicationPaths.Resolve(CreateProbe(devBase, release: false, portableFlag: flag));
            await Assert.That(paths.IsPortableMode).IsTrue();
            await Assert.That(paths.DataRoot).IsEqualTo(Path.Combine(devBase, "data"));
        }

        var releaseRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var releaseBase = Path.Combine(releaseRoot, "bin");
        var processPath = Path.Combine(releaseRoot, "LYBox.Launcher.Console.exe");
        foreach (var flag in new[] { "0", "false", "no", "off", " FALSE " })
        {
            var probe = CreateProbe(releaseBase, release: true, processPath: processPath, portableFlag: flag);
            var paths = ApplicationPaths.Resolve(probe);
            await Assert.That(paths.IsPortableMode).IsFalse();
            await Assert.That(paths.DataRoot).IsEqualTo(probe.UserDataRoot);
        }
    }

    [Test]
    public async Task Unknown_portable_flag_falls_back_to_layout_default()
    {
        var devBase = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var devPaths = ApplicationPaths.Resolve(CreateProbe(devBase, release: false, portableFlag: "maybe"));
        await Assert.That(devPaths.IsPortableMode).IsFalse();
        await Assert.That(devPaths.DataRoot).IsEqualTo(devPaths.UserDataRoot);

        var releaseRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var releaseProbe = CreateProbe(
            Path.Combine(releaseRoot, "bin"),
            release: true,
            processPath: Path.Combine(releaseRoot, "LYBox.Launcher.Console.exe"),
            portableFlag: "maybe");
        var releasePaths = ApplicationPaths.Resolve(releaseProbe);
        await Assert.That(releasePaths.IsPortableMode).IsTrue();
        await Assert.That(releasePaths.DataRoot).IsEqualTo(Path.Combine(releaseRoot, "data"));
    }

    private static ApplicationPathProbe CreateProbe(
        string appBase,
        bool release,
        string? processPath = null,
        string? dataRoot = null,
        string? portableFlag = null,
        Func<string, bool>? writable = null,
        bool allowFallback = false) => new()
    {
        AppBaseDirectory = appBase,
        ProcessPath = processPath,
        DataRootOverride = dataRoot,
        PortableFlag = portableFlag,
        AllowDataRootOverrideFallback = allowFallback,
        UserDataRoot = Path.Combine(Path.GetTempPath(), "lybox-user-data"),
        IsReleaseLayout = release,
        DirectoryWritable = writable ?? (_ => true)
    };
}
