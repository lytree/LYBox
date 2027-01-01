using LYBox.Plugin.Shared.Web;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests.Web;

public class WebSessionRegistryTests
{
    [Test]
    public async Task Validate_有效会话_校验插件页面和默认有效期()
    {
        using var registry = new WebSessionRegistry();
        var before = DateTimeOffset.UtcNow;
        var token = registry.CreateSession("plugin-a", "page-1");

        var valid = registry.Validate(token, "plugin-a", origin: null, pageId: "page-1");
        await Assert.That(valid).IsTrue();
        await Assert.That(registry.Validate(token, "plugin-b")).IsFalse();
        await Assert.That(registry.Validate(token, "plugin-a", pageId: "page-2")).IsFalse();
        await Assert.That(registry.Validate("unknown", "plugin-a")).IsFalse();

        await Assert.That(registry.Validate(token, "plugin-a", origin: null, ownOrigin: null, out var session)).IsTrue();
        await Assert.That(session.PluginId).IsEqualTo("plugin-a");
        await Assert.That(session.PageId).IsEqualTo("page-1");
        await Assert.That(session.ExpiresAt).IsGreaterThanOrEqualTo(before.AddHours(8).AddSeconds(-5));
        await Assert.That(session.ExpiresAt).IsLessThanOrEqualTo(DateTimeOffset.UtcNow.AddHours(8).AddSeconds(5));
    }

    [Test]
    public async Task Validate_过期会话_拒绝且重复校验安全()
    {
        using var registry = new WebSessionRegistry();
        var token = registry.CreateSession("plugin-a", expires: TimeSpan.Zero);

        await Assert.That(registry.Validate(token, "plugin-a")).IsFalse();
        await Assert.That(registry.Validate(token, "plugin-a")).IsFalse();
    }

    [Test]
    public async Task Validate_到期定时器撤销会话()
    {
        using var registry = new WebSessionRegistry();
        var token = registry.CreateSession("plugin-a", expires: TimeSpan.FromMilliseconds(30));

        var expired = false;
        for (var i = 0; i < 100 && !expired; i++)
        {
            await Task.Delay(20);
            expired = !registry.Validate(token, "plugin-a");
        }

        await Assert.That(expired).IsTrue();
    }

    [Test]
    public async Task RevokeSession_幂等撤销_不影响其他会话()
    {
        using var registry = new WebSessionRegistry();
        var first = registry.CreateSession("plugin-a");
        var second = registry.CreateSession("plugin-a");

        registry.RevokeSession(first);
        registry.RevokeSession(first);
        registry.RevokeSession(null);

        await Assert.That(registry.Validate(first, "plugin-a")).IsFalse();
        await Assert.That(registry.Validate(second, "plugin-a")).IsTrue();
    }

    [Test]
    public async Task RevokePluginSessions_只撤销目标插件()
    {
        using var registry = new WebSessionRegistry();
        var a1 = registry.CreateSession("plugin-a");
        var a2 = registry.CreateSession("plugin-a");
        var b = registry.CreateSession("plugin-b");

        await Assert.That(registry.RevokePluginSessions("plugin-a")).IsEqualTo(2);
        await Assert.That(registry.RevokePluginSessions("plugin-a")).IsEqualTo(0);
        await Assert.That(registry.Validate(a1, "plugin-a")).IsFalse();
        await Assert.That(registry.Validate(a2, "plugin-a")).IsFalse();
        await Assert.That(registry.Validate(b, "plugin-b")).IsTrue();
    }

    [Test]
    public async Task Lifetime_文档取消后会话失效()
    {
        using var registry = new WebSessionRegistry();
        using var lifetime = new CancellationTokenSource();
        var token = registry.CreateSession("plugin-a", lifetime: lifetime.Token);
        await Assert.That(registry.Validate(token, "plugin-a", origin: null, ownOrigin: null, out var session)).IsTrue();

        await lifetime.CancelAsync();

        await Assert.That(registry.Validate(token, "plugin-a")).IsFalse();
        await Assert.That(session.CancellationToken.IsCancellationRequested).IsTrue();
    }

    [Test]
    public async Task CreateSession_已取消文档_拒绝签发()
    {
        using var registry = new WebSessionRegistry();
        using var lifetime = new CancellationTokenSource();
        await lifetime.CancelAsync();

        await Assert.That(() => registry.CreateSession("plugin-a", lifetime: lifetime.Token))
            .Throws<OperationCanceledException>();
    }

    [Test]
    public async Task Validate_Origin按Uri_authority精确比较()
    {
        var allowed = new[] { new Uri("http://localhost:5173/proxy") };
        using var registry = new WebSessionRegistry(allowed);
        var token = registry.CreateSession("plugin-a");
        var own = new Uri("http://127.0.0.1:43210");

        await Assert.That(registry.Validate(token, "plugin-a", "http://127.0.0.1:43210/", own, out _)).IsTrue();
        await Assert.That(registry.Validate(token, "plugin-a", "http://localhost:5173", own, out _)).IsTrue();
        await Assert.That(registry.Validate(token, "plugin-a", "HTTP://LOCALHOST:5173/", own, out _)).IsTrue();
        await Assert.That(registry.Validate(token, "plugin-a", "http://localhost:5174", own, out _)).IsFalse();
        await Assert.That(registry.Validate(token, "plugin-a", "https://localhost:5173", own, out _)).IsFalse();
        await Assert.That(registry.Validate(token, "plugin-a", "http://localhost.evil.example:5173", own, out _)).IsFalse();
        await Assert.That(registry.Validate(token, "plugin-a", "not-a-uri", own, out _)).IsFalse();
        await Assert.That(registry.Validate(token, "plugin-a", null, own, out _)).IsTrue();
    }

    [Test]
    public async Task CreateSession_专属Origin仅接受loopback并优先于全局白名单()
    {
        using var registry = new WebSessionRegistry(new[] { new Uri("http://localhost:5173") });
        var token = registry.CreateSession(
            "plugin-a",
            allowedOrigins: new[] { "http://127.0.0.1:6000" });
        var own = new Uri("http://127.0.0.1:43210");

        await Assert.That(registry.Validate(token, "plugin-a", "http://127.0.0.1:6000", own, out _)).IsTrue();
        await Assert.That(registry.Validate(token, "plugin-a", "http://localhost:5173", own, out _)).IsFalse();
        await Assert.That(registry.Validate(token, "plugin-a", "http://127.0.0.1:43210", own, out _)).IsFalse();

        await Assert.That(() => registry.CreateSession(
                "plugin-a", allowedOrigins: new[] { "https://example.com" }))
            .Throws<ArgumentException>();
        await Assert.That(() => registry.CreateSession(
                "plugin-a", allowedOrigins: new[] { "http://127.0.0.1:6000/path" }))
            .Throws<ArgumentException>();
        await Assert.That(() => registry.CreateSession(
                "plugin-a", allowedOrigins: Array.Empty<string>()))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task Dispose_取消异常隔离且重复调用幂等()
    {
        var errors = 0;
        var registry = new WebSessionRegistry(reportCancellationError: _ => errors++);
        var first = registry.CreateSession("plugin-a");
        var second = registry.CreateSession("plugin-a");
        registry.Validate(first, "plugin-a", origin: null, ownOrigin: null, out var firstSession);
        registry.Validate(second, "plugin-a", origin: null, ownOrigin: null, out _);
        using var throwing = firstSession.CancellationToken.Register(() =>
            throw new InvalidOperationException("cancellation callback failed"));

        registry.Dispose();
        registry.Dispose();

        await Assert.That(errors).IsEqualTo(1);
        await Assert.That(firstSession.CancellationToken.IsCancellationRequested).IsTrue();
        await Assert.That(registry.Validate(second, "plugin-a")).IsFalse();
        await Assert.That(() => registry.CreateSession("plugin-a")).Throws<ObjectDisposedException>();
    }
}
