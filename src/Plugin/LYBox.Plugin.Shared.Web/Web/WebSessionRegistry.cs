using System.Security.Cryptography;

namespace LYBox.Plugin.Shared.Web;

/// <summary>
/// 文档级 Web 会话注册表。token 只授予指定插件，并可附加页面、Origin、文档生命周期与到期约束。
/// 所有字典操作均在锁内完成；取消回调在锁外执行，单个回调异常不会阻断其他会话的撤销。
/// </summary>
public sealed class WebSessionRegistry : IDisposable
{
    /// <summary>未显式指定有效期时的会话寿命（8 小时）。</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(8);

    private readonly Dictionary<string, Entry> _sessions = new(StringComparer.Ordinal);
    private readonly HashSet<OriginEndpoint> _allowedOrigins;
    private readonly Action<Exception>? _reportCancellationError;
    private readonly object _gate = new();
    private bool _disposed;

    /// <param name="allowedOrigins">全局显式开发来源白名单；自身服务 Origin 在授权时另行传入。</param>
    /// <param name="reportCancellationError">可选的取消回调异常诊断。</param>
    public WebSessionRegistry(
        IEnumerable<Uri>? allowedOrigins = null,
        Action<Exception>? reportCancellationError = null)
    {
        _reportCancellationError = reportCancellationError;
        _allowedOrigins = new HashSet<OriginEndpoint>();
        if (allowedOrigins is null) return;

        foreach (var origin in allowedOrigins)
        {
            // 显式白名单沿用 WebHostService.ParseOrigins 的语义：只比较 authority，允许开发代理 URL 带路径。
            if (TryCreateOrigin(origin?.AbsoluteUri, requireLoopback: false, requireExactOrigin: false, out var endpoint))
                _allowedOrigins.Add(endpoint);
        }
    }

    /// <summary>
    /// 创建会话。保留仅传 <paramref name="pluginId"/> 的既有调用方式。
    /// </summary>
    /// <param name="pluginId">会话可访问的插件 ID。</param>
    /// <param name="pageId">可选页面标识；授权时必须精确匹配。</param>
    /// <param name="allowedOrigins">可选的会话专属 Origin 白名单；条目必须为 loopback HTTP(S) Origin。</param>
    /// <param name="lifetime">文档生命周期；取消后会话立即失去授权。</param>
    /// <param name="expires">有效时长；为 null 时使用 <see cref="DefaultLifetime"/>，非正值表示立即过期。</param>
    public string CreateSession(
        string pluginId,
        string? pageId = null,
        IEnumerable<string>? allowedOrigins = null,
        CancellationToken lifetime = default,
        TimeSpan? expires = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        if (pageId is not null && string.IsNullOrWhiteSpace(pageId))
            throw new ArgumentException("pageId 不能为空白字符串。", nameof(pageId));
        lifetime.ThrowIfCancellationRequested();

        HashSet<OriginEndpoint>? sessionOrigins = null;
        if (allowedOrigins is not null)
        {
            sessionOrigins = new HashSet<OriginEndpoint>();
            foreach (var origin in allowedOrigins)
            {
                if (!TryCreateOrigin(origin, requireLoopback: true, requireExactOrigin: true, out var endpoint))
                    throw new ArgumentException(
                        "Web session origins must be loopback HTTP(S) origins without a path, query, fragment or user info.",
                        nameof(allowedOrigins));
                sessionOrigins.Add(endpoint);
            }

            if (sessionOrigins.Count == 0)
                throw new ArgumentException("A non-empty Web session origin list is required.", nameof(allowedOrigins));
        }

        var duration = expires ?? DefaultLifetime;
        var now = DateTimeOffset.UtcNow;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var session = new WebSession(
            token,
            pluginId,
            pageId ?? string.Empty,
            now.Add(duration),
            source.Token);
        // 定时器回调只捕获 token，不捕获 Entry，避免回调与注册表相互长期引用。
        var expiry = new Timer(
            _ => RevokeSession(token),
            null,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (lifetime.IsCancellationRequested)
            {
                source.Dispose();
                expiry.Dispose();
                throw new OperationCanceledException(lifetime);
            }

            var entry = new Entry(session, sessionOrigins, source, expiry);
            _sessions.Add(token, entry);
            // 外部 lifetime 由 linked CTS 反映到 Source；不在此注册回调，避免回调内
            // Dispose 自身 CancellationTokenRegistration 时发生等待死锁。
            var dueTime = duration <= TimeSpan.Zero ? TimeSpan.Zero : duration;
            try
            {
                expiry.Change(dueTime, Timeout.InfiniteTimeSpan);
            }
            catch
            {
                _sessions.Remove(token);
                source.Dispose();
                expiry.Dispose();
                throw;
            }
        }

        return token;
    }

    /// <summary>校验 token、插件、页面与 Origin；不返回会话生命周期。</summary>
    public bool Validate(
        string token,
        string pluginId,
        string? origin = null,
        string? pageId = null) =>
        ValidateCore(token, pluginId, origin, pageId, ownOrigin: null, out _);

    /// <summary>校验 HTTP 请求并返回可链接到 SSE/请求生命周期的会话。</summary>
    public bool Validate(
        string token,
        string pluginId,
        string? origin,
        Uri? ownOrigin,
        out WebSession session) =>
        ValidateCore(token, pluginId, origin, pageId: null, ownOrigin, out session);

    private bool ValidateCore(
        string token,
        string pluginId,
        string? origin,
        string? pageId,
        Uri? ownOrigin,
        out WebSession session)
    {
        session = null!;
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(pluginId))
            return false;

        Entry? expired = null;
        try
        {
            lock (_gate)
            {
                if (_disposed || !_sessions.TryGetValue(token, out var entry))
                    return false;

                if (entry.Source.IsCancellationRequested
                    || DateTimeOffset.UtcNow >= entry.Session.ExpiresAt)
                {
                    _sessions.Remove(token);
                    expired = entry;
                    return false;
                }

                if (!string.Equals(entry.Session.PluginId, pluginId, StringComparison.Ordinal)
                    || (pageId is not null
                        && !string.Equals(entry.Session.PageId, pageId, StringComparison.Ordinal)))
                    return false;

                if (origin is not null)
                {
                    if (!TryCreateOrigin(origin, requireLoopback: false, requireExactOrigin: true, out var requestOrigin))
                        return false;

                    if (entry.AllowedOrigins is not null)
                    {
                        if (!entry.AllowedOrigins.Contains(requestOrigin))
                            return false;
                    }
                    else
                    {
                        var isOwnOrigin = ownOrigin is not null
                            && TryCreateOrigin(ownOrigin.AbsoluteUri, requireLoopback: false, requireExactOrigin: false, out var own)
                            && requestOrigin == own;
                        if (!isOwnOrigin && !_allowedOrigins.Contains(requestOrigin))
                            return false;
                    }
                }

                session = entry.Session;
                return true;
            }
        }
        finally
        {
            if (expired is not null)
                CancelEntry(expired);
        }
    }

    /// <summary>撤销单个会话；未知、空或已撤销 token 均为 no-op。</summary>
    public void RevokeSession(string? token)
    {
        if (string.IsNullOrEmpty(token)) return;

        Entry? entry;
        lock (_gate)
        {
            if (!_sessions.Remove(token, out entry))
                return;
        }
        CancelEntry(entry);
    }

    /// <summary>撤销指定插件的全部会话，返回本次实际移除的数量。</summary>
    public int RevokePluginSessions(string pluginId)
    {
        if (string.IsNullOrEmpty(pluginId)) return 0;

        Entry[] removed;
        lock (_gate)
        {
            removed = _sessions.Values
                .Where(entry => string.Equals(entry.Session.PluginId, pluginId, StringComparison.Ordinal))
                .ToArray();
            foreach (var entry in removed)
                _sessions.Remove(entry.Session.Token);
        }

        foreach (var entry in removed)
            CancelEntry(entry);
        return removed.Length;
    }

    /// <summary>撤销全部会话，但保留注册表可继续签发新会话（供服务停止后重启）。</summary>
    public int RevokeAllSessions()
    {
        Entry[] removed;
        lock (_gate)
        {
            if (_disposed) return 0;
            removed = _sessions.Values.ToArray();
            _sessions.Clear();
        }

        foreach (var entry in removed)
            CancelEntry(entry);
        return removed.Length;
    }

    /// <summary>释放全部会话与定时器；重复调用幂等。</summary>
    public void Dispose()
    {
        Entry[] removed;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            removed = _sessions.Values.ToArray();
            _sessions.Clear();
        }

        foreach (var entry in removed)
            CancelEntry(entry);
    }

    private void CancelEntry(Entry entry)
    {
        entry.Expiry.Dispose();
        try
        {
            entry.Source.Cancel();
        }
        catch (AggregateException ex)
        {
            ReportCancellationError(ex);
        }
        catch (ObjectDisposedException)
        {
            // 极小的并发释放竞态：撤销仍应视为成功。
        }
        finally
        {
            entry.Source.Dispose();
        }
    }

    private void ReportCancellationError(Exception error)
    {
        try { _reportCancellationError?.Invoke(error); }
        catch { /* 诊断回调不得中断其余会话清理。 */ }
    }

    private static bool TryCreateOrigin(
        string? raw,
        bool requireLoopback,
        bool requireExactOrigin,
        out OriginEndpoint endpoint)
    {
        endpoint = default;
        if (string.IsNullOrWhiteSpace(raw)
            || !Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || !uri.IsAbsoluteUri
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || (requireExactOrigin && (
                uri.AbsolutePath.Length > 1
                || (uri.AbsolutePath.Length == 1 && uri.AbsolutePath != "/")
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment))))
        {
            return false;
        }

        if (requireLoopback && !uri.IsLoopback)
            return false;

        endpoint = new OriginEndpoint(uri.Scheme.ToLowerInvariant(), uri.Host.ToLowerInvariant(), uri.Port);
        return true;
    }

    private sealed record Entry(
        WebSession Session,
        HashSet<OriginEndpoint>? AllowedOrigins,
        CancellationTokenSource Source,
        Timer Expiry);

    private readonly record struct OriginEndpoint(string Scheme, string Host, int Port);
}

/// <summary>已签发的 Web 会话快照。</summary>
public sealed class WebSession
{
    internal WebSession(
        string token,
        string pluginId,
        string pageId,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        Token = token;
        PluginId = pluginId;
        PageId = pageId;
        ExpiresAt = expiresAt;
        CancellationToken = cancellationToken;
    }

    public string Token { get; }
    public string PluginId { get; }
    public string PageId { get; }
    public DateTimeOffset ExpiresAt { get; }

    internal CancellationToken CancellationToken { get; }
}
