using System.Runtime.ExceptionServices;
using Darkraise.Net.Http.Internal;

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
        IAsyncDisposable? asyncDisposableOwner = null
    )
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

    public string? GetSingleHeader(string name) =>
        Headers.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;

    internal void AttachDeadline(CancellationTokenSource deadline)
    {
        _content = new DeadlineReadStream(Content, deadline);
    }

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
        ExceptionDispatchInfo? failure = null;
        try
        {
            content?.Dispose();
        }
        catch (Exception exception)
        {
            failure = ExceptionDispatchInfo.Capture(exception);
        }
        finally
        {
            try
            {
                disposableOwner?.Dispose();
            }
            catch (Exception exception)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                try
                {
                    asyncDisposableOwner?.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                catch (Exception exception)
                {
                    failure ??= ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    try
                    {
                        onDispose?.Invoke();
                    }
                    catch (Exception exception)
                    {
                        failure ??= ExceptionDispatchInfo.Capture(exception);
                    }
                }
            }
        }
        failure?.Throw();
    }

    public async ValueTask DisposeAsync()
    {
        var content = Interlocked.Exchange(ref _content, null);
        var disposableOwner = Interlocked.Exchange(ref _disposableOwner, null);
        var asyncDisposableOwner = Interlocked.Exchange(ref _asyncDisposableOwner, null);
        var onDispose = Interlocked.Exchange(ref _onDispose, null);
        ExceptionDispatchInfo? failure = null;
        try
        {
            if (content is not null)
                await content.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = ExceptionDispatchInfo.Capture(exception);
        }
        finally
        {
            try
            {
                disposableOwner?.Dispose();
            }
            catch (Exception exception)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                try
                {
                    if (asyncDisposableOwner is not null)
                        await asyncDisposableOwner.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    failure ??= ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    try
                    {
                        onDispose?.Invoke();
                    }
                    catch (Exception exception)
                    {
                        failure ??= ExceptionDispatchInfo.Capture(exception);
                    }
                    GC.SuppressFinalize(this);
                }
            }
        }
        failure?.Throw();
    }
}
