using LYBox.Plugin.Shared.Rpc;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests.Rpc;

public sealed class WebRpcCallTrackerTests
{
    [Test]
    public async Task TryBegin_重复活动ID被拒绝_完成释放后可复用()
    {
        var tracker = new WebRpcCallTracker();
        using var lifetime = new CancellationTokenSource();

        var firstBegin = tracker.TryBegin("call-1", 1, lifetime.Token, out var first);
        var duplicateBegin = tracker.TryBegin("call-1", 1, lifetime.Token, out var duplicate);

        await Assert.That(firstBegin).IsTrue();
        await Assert.That(first).IsNotNull();
        await Assert.That(duplicateBegin).IsFalse();
        await Assert.That(duplicate).IsNull();

        first!.Dispose();
        var retryBegin = tracker.TryBegin("call-1", 1, lifetime.Token, out var retry);
        await Assert.That(retryBegin).IsTrue();
        await Assert.That(retry).IsNotNull();
        retry!.Dispose();
    }

    [Test]
    public async Task Cancel_只取消指定文档和ID_释放后返回false()
    {
        var tracker = new WebRpcCallTracker();
        using var lifetime = new CancellationTokenSource();
        tracker.TryBegin("call-1", 1, lifetime.Token, out var first);
        tracker.TryBegin("call-2", 1, lifetime.Token, out var sameDocumentOtherCall);
        tracker.TryBegin("call-1", 2, lifetime.Token, out var otherDocument);

        var cancelled = tracker.Cancel("call-1", 1);

        await Assert.That(cancelled).IsTrue();
        await Assert.That(first!.Token.IsCancellationRequested).IsTrue();
        await Assert.That(sameDocumentOtherCall!.Token.IsCancellationRequested).IsFalse();
        await Assert.That(otherDocument!.Token.IsCancellationRequested).IsFalse();
        await Assert.That(tracker.Cancel("missing", 1)).IsFalse();

        first.Dispose();
        await Assert.That(tracker.Cancel("call-1", 1)).IsFalse();
        sameDocumentOtherCall.Dispose();
        otherDocument.Dispose();
    }

    [Test]
    public async Task CancelDocument与CancelAll_不影响新文档同ID()
    {
        var tracker = new WebRpcCallTracker();
        using var lifetime = new CancellationTokenSource();
        tracker.TryBegin("old-1", 1, lifetime.Token, out var oldOne);
        tracker.TryBegin("old-2", 1, lifetime.Token, out var oldTwo);
        tracker.TryBegin("other", 2, lifetime.Token, out var otherDocument);

        tracker.CancelDocument(1);

        await Assert.That(oldOne!.Token.IsCancellationRequested).IsTrue();
        await Assert.That(oldTwo!.Token.IsCancellationRequested).IsTrue();
        await Assert.That(otherDocument!.Token.IsCancellationRequested).IsFalse();

        tracker.TryBegin("old-1", 2, lifetime.Token, out var newSameId);
        tracker.CancelAll();

        await Assert.That(otherDocument.Token.IsCancellationRequested).IsTrue();
        await Assert.That(newSameId!.Token.IsCancellationRequested).IsTrue();

        oldOne.Dispose();
        oldTwo.Dispose();
        otherDocument.Dispose();
        newSameId.Dispose();
    }

    [Test]
    public async Task 文档生命周期取消_传播到调用令牌()
    {
        var tracker = new WebRpcCallTracker();
        using var lifetime = new CancellationTokenSource();
        tracker.TryBegin("call-1", 1, lifetime.Token, out var call);

        await lifetime.CancelAsync();

        await Assert.That(call!.Token.IsCancellationRequested).IsTrue();
        call.Dispose();
    }
}
