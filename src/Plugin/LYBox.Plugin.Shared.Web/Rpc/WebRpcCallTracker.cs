namespace LYBox.Plugin.Shared.Rpc;

/// <summary>
/// 按“文档版本 + 调用 ID”跟踪进行中的 RPC。每个调用持有独立的链接取消源，
/// 完成时只移除与自身键和实例匹配的记录，避免旧文档完成误删新文档同 ID 调用。
/// </summary>
public sealed class WebRpcCallTracker
{
    private readonly Dictionary<(long DocumentVersion, string Id), Call> _calls = new();
    private readonly Action<AggregateException>? _reportCancellationError;
    private readonly object _gate = new();

    public WebRpcCallTracker(Action<AggregateException>? reportCancellationError = null)
    {
        _reportCancellationError = reportCancellationError;
    }

    /// <summary>尝试登记调用。空白 ID、已取消文档或同文档重复活动 ID 返回 false。</summary>
    public bool TryBegin(
        string? id,
        long documentVersion,
        CancellationToken documentLifetime,
        out Call? call)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(id)
                || documentLifetime.IsCancellationRequested
                || _calls.ContainsKey((documentVersion, id)))
            {
                call = null;
                return false;
            }

            try
            {
                call = new Call(this, id, documentVersion, documentLifetime);
            }
            catch (ObjectDisposedException)
            {
                call = null;
                return false;
            }
            _calls.Add((documentVersion, id), call);
            return true;
        }
    }

    /// <summary>取消指定文档中的活动调用；未知、已完成或已释放的 ID 返回 false。取消记录由调用方 using 释放。</summary>
    public bool Cancel(string id, long documentVersion)
    {
        Call? call;
        lock (_gate)
            _calls.TryGetValue((documentVersion, id), out call);
        return call?.Cancel() == true;
    }

    /// <summary>取消指定文档版本的全部活动调用，不影响新文档中的同 ID 调用。</summary>
    public void CancelDocument(long documentVersion)
    {
        Call[] pending;
        lock (_gate)
        {
            pending = _calls
                .Where(pair => pair.Key.DocumentVersion == documentVersion)
                .Select(pair => pair.Value)
                .ToArray();
            foreach (var call in pending)
                _calls.Remove((documentVersion, call.Id));
        }

        foreach (var call in pending)
            call.Cancel();
    }

    /// <summary>取消并移除全部活动调用。单个取消失败不影响其余调用。</summary>
    public void CancelAll()
    {
        Call[] pending;
        lock (_gate)
        {
            pending = _calls.Values.ToArray();
            _calls.Clear();
        }

        foreach (var call in pending)
            call.Cancel();
    }

    private void ReportCancellationError(AggregateException error)
    {
        try { _reportCancellationError?.Invoke(error); }
        catch { /* 诊断回调不能阻断其余调用取消。 */ }
    }

    /// <summary>一次活动 RPC 的登记句柄；using 释放时自动从跟踪器移除。</summary>
    public sealed class Call : IDisposable
    {
        private readonly WebRpcCallTracker _owner;
        internal string Id => _id;
        private readonly string _id;
        private readonly long _documentVersion;
        private readonly CancellationTokenSource _cancellation;
        private readonly object _gate = new();
        private bool _disposed;

        internal Call(
            WebRpcCallTracker owner,
            string id,
            long documentVersion,
            CancellationToken documentLifetime)
        {
            _owner = owner;
            _id = id;
            _documentVersion = documentVersion;
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(documentLifetime);
            Token = _cancellation.Token;
        }

        /// <summary>链接文档生命周期与显式取消的调用级 token。</summary>
        public CancellationToken Token { get; }

        internal bool Cancel()
        {
            lock (_gate)
            {
                if (_disposed)
                    return false;

                try
                {
                    _cancellation.Cancel();
                }
                catch (AggregateException ex)
                {
                    _owner.ReportCancellationError(ex);
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
                return true;
            }
        }

        /// <summary>从活动表移除并释放取消源；重复调用幂等。</summary>
        public void Dispose()
        {
            lock (_owner._gate)
            {
                if (_owner._calls.TryGetValue((_documentVersion, _id), out var current)
                    && ReferenceEquals(current, this))
                {
                    _owner._calls.Remove((_documentVersion, _id));
                }
            }

            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _cancellation.Dispose();
            }
        }
    }
}
