using System.Net;
using System.Runtime.ExceptionServices;

namespace Darkraise.Net.Http;

public sealed class RestStreamResponse : IDisposable, IAsyncDisposable
{
    private HttpResponseMessage? _response;
    private Stream? _content;

    internal RestStreamResponse(HttpResponseMessage response, Stream content)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(content);

        _response = response;
        _content = content;
        StatusCode = response.StatusCode;
        ResponseUri = response.RequestMessage?.RequestUri;
        ContentType = response.Content.Headers.ContentType?.MediaType;
        Headers = response
            .Headers.Concat(response.Content.Headers)
            .GroupBy(header => header.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group.SelectMany(header => header.Value).ToArray(),
                StringComparer.OrdinalIgnoreCase
            );
    }

    public HttpStatusCode StatusCode { get; }

    public Uri? ResponseUri { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Headers { get; }

    public string? ContentType { get; }

    public Stream Content => _content ?? throw new ObjectDisposedException(nameof(RestStreamResponse));

    public void Dispose()
    {
        var content = Interlocked.Exchange(ref _content, null);
        var response = Interlocked.Exchange(ref _response, null);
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
                response?.Dispose();
            }
            catch (Exception exception)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }
        }
        failure?.Throw();
    }

    public async ValueTask DisposeAsync()
    {
        var content = Interlocked.Exchange(ref _content, null);
        var response = Interlocked.Exchange(ref _response, null);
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
                response?.Dispose();
            }
            catch (Exception exception)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }
            GC.SuppressFinalize(this);
        }
        failure?.Throw();
    }
}
