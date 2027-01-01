using LYBox.Plugin.Shared;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests;

/// <summary>
/// 环境变量门面与路径报告器的回归测试。WebView2、便携目录与诊断输出都依赖这些解析规则。
/// 这些用例修改进程级环境变量，必须串行执行并在结束后恢复。
/// </summary>
public sealed class LYBoxEnvTests
{
    [Test]
    [NotInParallel]
    public async Task Web_port_parsing_returns_zero_for_unset_invalid_or_out_of_range_values()
    {
        var previous = LYBoxEnv.Get(LYBoxEnv.WebPortKey);
        try
        {
            LYBoxEnv.Set(LYBoxEnv.WebPortKey, null);
            await Assert.That(LYBoxEnv.GetWebPortOrZero()).IsEqualTo(0);

            foreach (var raw in new[] { "abc", "0", "-1", "70000", "  " })
            {
                LYBoxEnv.Set(LYBoxEnv.WebPortKey, raw);
                await Assert.That(LYBoxEnv.GetWebPortOrZero()).IsEqualTo(0);
            }

            LYBoxEnv.Set(LYBoxEnv.WebPortKey, "5173");
            await Assert.That(LYBoxEnv.GetWebPortOrZero()).IsEqualTo(5173);
        }
        finally
        {
            LYBoxEnv.Set(LYBoxEnv.WebPortKey, previous);
        }
    }

    [Test]
    [NotInParallel]
    public async Task Dev_origins_are_split_trimmed_and_empty_entries_removed()
    {
        var previous = LYBoxEnv.Get(LYBoxEnv.DevOriginsKey);
        try
        {
            LYBoxEnv.Set(LYBoxEnv.DevOriginsKey, null);
            await Assert.That(LYBoxEnv.GetDevOrigins().Length).IsEqualTo(0);

            LYBoxEnv.Set(LYBoxEnv.DevOriginsKey, " http://localhost:5173 ; https://dev.example.com , ");
            var origins = LYBoxEnv.GetDevOrigins();
            await Assert.That(origins.Length).IsEqualTo(2);
            await Assert.That(origins[0]).IsEqualTo("http://localhost:5173");
            await Assert.That(origins[1]).IsEqualTo("https://dev.example.com");
        }
        finally
        {
            LYBoxEnv.Set(LYBoxEnv.DevOriginsKey, previous);
        }
    }

    [Test]
    [NotInParallel]
    public async Task Plugin_source_directory_replaces_hyphens_in_environment_key()
    {
        var pluginId = "lybox-plugin-test-" + Guid.NewGuid().ToString("N");
        var key = LYBoxEnv.PluginSrcPrefix + pluginId.Replace('-', '_');
        var previous = LYBoxEnv.Get(key);
        try
        {
            LYBoxEnv.SetPluginSrcDir(pluginId, "/tmp/plugin-src");
            await Assert.That(LYBoxEnv.GetPluginSrcDir(pluginId)).IsEqualTo("/tmp/plugin-src");

            LYBoxEnv.SetPluginSrcDir(pluginId, null);
            await Assert.That(LYBoxEnv.GetPluginSrcDir(pluginId)).IsNull();
        }
        finally
        {
            LYBoxEnv.Set(key, previous);
        }
    }

    [Test]
    [NotInParallel]
    public async Task Host_data_root_prefers_initialized_app_context_over_environment()
    {
        var previousEnv = LYBoxEnv.Get(LYBoxEnv.DataRootKey);
        var previousContext = AppContext.GetData(LYBoxEnv.HostDataRootAppContextKey) as string;
        try
        {
            var environmentRoot = Path.Combine(Path.GetTempPath(), "lybox-env-root-" + Guid.NewGuid().ToString("N"));
            var fixedRoot = Path.Combine(Path.GetTempPath(), "lybox-fixed-root-" + Guid.NewGuid().ToString("N"));
            LYBoxEnv.Set(LYBoxEnv.DataRootKey, environmentRoot);
            AppContext.SetData(LYBoxEnv.HostDataRootAppContextKey, null);

            await Assert.That(PathsReport.ResolveHostDataRoot())
                .IsEqualTo(Path.GetFullPath(environmentRoot));

            AppContext.SetData(LYBoxEnv.HostDataRootAppContextKey, fixedRoot);
            await Assert.That(PathsReport.ResolveHostDataRoot()).IsEqualTo(fixedRoot);
            await Assert.That(PathsReport.CurrentHostDataRoot).IsEqualTo(fixedRoot);

            AppContext.SetData(LYBoxEnv.HostDataRootAppContextKey, null);
            LYBoxEnv.Set(LYBoxEnv.DataRootKey, null);
            var fallback = PathsReport.ResolveHostDataRoot();
            await Assert.That(Path.IsPathRooted(fallback)).IsTrue();
            await Assert.That(fallback.EndsWith("LYBox", StringComparison.Ordinal)).IsTrue();
        }
        finally
        {
            LYBoxEnv.Set(LYBoxEnv.DataRootKey, previousEnv);
            AppContext.SetData(LYBoxEnv.HostDataRootAppContextKey, previousContext);
        }
    }

    [Test]
    [NotInParallel]
    public async Task Early_and_boot_path_reports_include_resolved_data_root()
    {
        var previousEnv = LYBoxEnv.Get(LYBoxEnv.DataRootKey);
        var previousContext = AppContext.GetData(LYBoxEnv.HostDataRootAppContextKey) as string;
        try
        {
            var root = Path.Combine(Path.GetTempPath(), "lybox-report-" + Guid.NewGuid().ToString("N"));
            LYBoxEnv.Set(LYBoxEnv.DataRootKey, root);
            AppContext.SetData(LYBoxEnv.HostDataRootAppContextKey, null);

            var early = PathsReport.BuildEarlyLines(["--web-dev"], consoleMode: true);
            await Assert.That(early.Any(line => line.StartsWith(PathsReport.EarlyPrefix, StringComparison.Ordinal))).IsTrue();
            await Assert.That(early.Any(line => line.Contains(Path.GetFullPath(root), StringComparison.Ordinal))).IsTrue();

            var boot = PathsReport.BuildBootLines();
            await Assert.That(boot.Any(line => line.StartsWith(PathsReport.BootPrefix, StringComparison.Ordinal))).IsTrue();
            await Assert.That(boot.Any(line => line.Contains(Path.GetFullPath(root), StringComparison.Ordinal))).IsTrue();
        }
        finally
        {
            LYBoxEnv.Set(LYBoxEnv.DataRootKey, previousEnv);
            AppContext.SetData(LYBoxEnv.HostDataRootAppContextKey, previousContext);
        }
    }
}
