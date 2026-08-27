namespace Darkraise.Crawling.Internal;

internal interface ICrawlTransport
{
    Task<CrawlTransportResponse> OpenAsync(Uri uri, string userAgent, TimeSpan timeout, CancellationToken cancellationToken);
}

internal sealed class CrawlTransportResponse : IDisposable, IAsyncDisposable
{
    private Stream? _content;
    private IDisposable? _disposableOwner;
    private IAsyncDisposable? _asyncDisposableOwner;
    private Action? _onDispose;

    public CrawlTransportResponse(
        Uri responseUri,
        int statusCode,
        string? contentType,
        Stream content,
        IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
        IDisposable? disposableOwner = null,
        IAsyncDisposable? asyncDisposableOwner = null)
    {
        ArgumentNullException.ThrowIfNull(responseUri);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(headers);
        ResponseUri = responseUri;
        StatusCode = statusCode;
        ContentType = contentType;
        _content = content;
        Headers = headers;
        _disposableOwner = disposableOwner;
        _asyncDisposableOwner = asyncDisposableOwner;
    }

    public Uri ResponseUri { get; }

    public int StatusCode { get; }

    public string? ContentType { get; }

    public Stream Content => _content ?? throw new ObjectDisposedException(nameof(CrawlTransportResponse));

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Headers { get; }

    public string? GetSingleHeader(string name) => Headers.TryGetValue(name, out var values) ? values.FirstOrDefault() : null;

    internal void AttachDisposeAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Interlocked.CompareExchange(ref _onDispose, action, null) is not null)
            throw new InvalidOperationException("A crawl transport response can have only one disposal action.");
        if (_content is null && Interlocked.Exchange(ref _onDispose, null) is { } detachedAction)
            detachedAction();
    }

    public void Dispose()
    {
        var content = Interlocked.Exchange(ref _content, null);
        var disposableOwner = Interlocked.Exchange(ref _disposableOwner, null);
        var asyncDisposableOwner = Interlocked.Exchange(ref _asyncDisposableOwner, null);
        var onDispose = Interlocked.Exchange(ref _onDispose, null);
        content?.Dispose();
        disposableOwner?.Dispose();
        if (asyncDisposableOwner is not null)
            asyncDisposableOwner.DisposeAsync().AsTask().GetAwaiter().GetResult();
        onDispose?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        var content = Interlocked.Exchange(ref _content, null);
        var disposableOwner = Interlocked.Exchange(ref _disposableOwner, null);
        var asyncDisposableOwner = Interlocked.Exchange(ref _asyncDisposableOwner, null);
        var onDispose = Interlocked.Exchange(ref _onDispose, null);
        if (content is not null)
            await content.DisposeAsync().ConfigureAwait(false);
        disposableOwner?.Dispose();
        if (asyncDisposableOwner is not null)
            await asyncDisposableOwner.DisposeAsync().ConfigureAwait(false);
        onDispose?.Invoke();
        GC.SuppressFinalize(this);
    }
}
