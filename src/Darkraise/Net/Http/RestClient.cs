using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Internal;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;
using Darkraise.Net.Http.Serialization;

namespace Darkraise.Net.Http;

public sealed class RestClient : IRestClient
{
    private static readonly ConditionalWeakTable<HttpResponseMessage, HttpRequestException> RefusedBodies = [];

    private readonly HttpClient _httpClient;
    private readonly JsonContentSerializer _serializer;
    private readonly RetryPolicy? _retryPolicy;
    private readonly TimeProvider _timeProvider;
    private readonly long _maxResponseBytes;
    private bool _disposed;

    /// <summary>
    /// The options the client was built with. <see cref="RestClientOptions.Authenticator"/>,
    /// <see cref="RestClientOptions.BaseUrl"/> and, for a request body built by <c>WithJsonBody</c>,
    /// <see cref="RestClientOptions.JsonSerializerOptions"/> and <see cref="RestClientOptions.TypeInfoResolver"/>
    /// are read on every request; every other option, and those two for response bodies, is read once when the
    /// client is constructed, so changing it afterwards has no effect. <see cref="RestClientOptions.Retry"/> is read
    /// once too, but the members of the <see cref="RetryOptions"/> instance it names are read on every request.
    /// </summary>
    public RestClientOptions Options { get; }
    public MiddlewarePipeline Middleware { get; } = new();

    public RestClient(RestClientOptions? options = null)
        : this(options, TimeProvider.System) { }

    // Drives the request deadline and the per-read body timeout; HttpClient.Timeout stays on the real clock.
    internal RestClient(RestClientOptions? options, TimeProvider timeProvider)
        : this(options, timeProvider, CreateHandler(options ?? new RestClientOptions())) { }

    internal RestClient(RestClientOptions? options, TimeProvider timeProvider, HttpMessageHandler handler)
    {
        _timeProvider = timeProvider;
        Options = options ?? new RestClientOptions();

        if (Options.MaxResponseBytes is < 1 or > int.MaxValue)
        {
            handler.Dispose();
            throw new ArgumentOutOfRangeException(
                nameof(options),
                Options.MaxResponseBytes,
                "MaxResponseBytes must be between 1 and Int32.MaxValue."
            );
        }

        _maxResponseBytes = Options.MaxResponseBytes;
        _httpClient = new HttpClient(handler) { Timeout = Options.Timeout };

        if (!string.IsNullOrEmpty(Options.UserAgent))
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(Options.UserAgent);

        foreach (var (key, value) in Options.DefaultHeaders)
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(key, value);

        _serializer = new JsonContentSerializer(Options.JsonSerializerOptions, Options.TypeInfoResolver);
        _retryPolicy = Options.Retry is not null ? new RetryPolicy(Options.Retry) : null;
    }

    internal static SocketsHttpHandler CreateHandler(RestClientOptions options)
    {
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = options.PooledConnectionLifetime };

        if (options.Proxy is not null)
            handler.Proxy = options.Proxy;

        if (!options.FollowRedirects)
            handler.AllowAutoRedirect = false;
        else
            handler.MaxAutomaticRedirections = options.MaxRedirects;

        if (options.AutoDecompress)
            handler.AutomaticDecompression = DecompressionMethods.All;

        return handler;
    }

    public RestClient(Action<RestClientOptions> configure)
        : this(ApplyConfigure(configure)) { }

    private static RestClientOptions ApplyConfigure(Action<RestClientOptions> configure)
    {
        var options = new RestClientOptions();
        configure(options);
        return options;
    }

    public RestRequestBuilder Get(string resource) => new(this, HttpMethod.Get, resource);

    public RestRequestBuilder Post(string resource) => new(this, HttpMethod.Post, resource);

    public RestRequestBuilder Put(string resource) => new(this, HttpMethod.Put, resource);

    public RestRequestBuilder Patch(string resource) => new(this, HttpMethod.Patch, resource);

    public RestRequestBuilder Delete(string resource) => new(this, HttpMethod.Delete, resource);

    public async Task<RestResponse> ExecuteAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        // Fix #3: Guard against use after disposal.
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            HttpResponseMessage httpResponse = _retryPolicy is not null
                ? await _retryPolicy.ExecuteAsync(request, () => SendBufferedAsync(request, cancellationToken), cancellationToken)
                : await SendBufferedAsync(request, cancellationToken);

            var failed = false;
            try
            {
                return await BuildResponseAsync(httpResponse, request.Method);
            }
            catch
            {
                failed = true;
                throw;
            }
            finally
            {
                try
                {
                    httpResponse.Dispose();
                }
                catch when (failed) { }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return new RestResponse { ErrorMessage = ex.Message, ErrorException = ex };
        }
    }

    /// <summary>Executes the request and deserializes a successful response body as <typeparamref name="T"/>.</summary>
    /// <remarks>
    /// A malformed body becomes a failed <see cref="RestResponse{T}"/>. A <typeparamref name="T"/> that
    /// <see cref="RestClientOptions.TypeInfoResolver"/> does not list, where reflection is off (NativeAOT), throws
    /// <see cref="NotSupportedException"/>.
    /// </remarks>
    public async Task<RestResponse<T>> ExecuteAsync<T>(RestRequest request, CancellationToken cancellationToken = default)
    {
        // Fix #3: Guard against use after disposal.
        ObjectDisposedException.ThrowIf(_disposed, this);

        var response = await ExecuteAsync(request, cancellationToken);

        T? data = default;
        if (response.IsSuccessful && response.Content is not null)
        {
            try
            {
                data = _serializer.Deserialize<T>(response.Content);
            }
            catch (JsonException ex)
            {
                return new RestResponse<T>
                {
                    StatusCode = response.StatusCode,
                    Content = response.Content,
                    Headers = response.Headers,
                    ContentType = response.ContentType,
                    ResponseUri = response.ResponseUri,
                    ErrorMessage = $"Deserialization failed: {ex.Message}",
                    ErrorException = ex,
                };
            }
        }

        return new RestResponse<T>
        {
            StatusCode = response.StatusCode,
            Content = response.Content,
            RawBytes = response.RawBytes,
            Headers = response.Headers,
            ContentType = response.ContentType,
            ResponseUri = response.ResponseUri,
            ErrorMessage = response.ErrorMessage,
            ErrorException = response.ErrorException,
            Data = data,
        };
    }

    public async Task<RestStreamResponse> OpenResponseAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await OpenResponseCoreAsync(request, useRetry: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RestStreamResponse> OpenResponseCoreAsync(
        RestRequest request,
        bool useRetry,
        CancellationToken cancellationToken
    )
    {
        CancellationTokenSource? deadline = null;
        HttpResponseMessage? httpResponse = null;
        var failed = false;
        try
        {
            async Task<HttpResponseMessage> SendAttemptAsync()
            {
                deadline?.Dispose();
                deadline = CreateDeadline(request, cancellationToken);
                return await SendAsync(request, bufferBody: false, deadline.Token).ConfigureAwait(false);
            }

            httpResponse =
                useRetry && _retryPolicy is not null
                    ? await _retryPolicy.ExecuteAsync(request, SendAttemptAsync, cancellationToken).ConfigureAwait(false)
                    : await SendAttemptAsync().ConfigureAwait(false);
            var content = await httpResponse.Content.ReadAsStreamAsync(deadline!.Token).ConfigureAwait(false);
            var readTimeout = Timeout.InfiniteTimeSpan;
            if (!HasRequestTimeout(request))
            {
                // A caller-owned stream can legitimately outlive the client-wide timeout (large
                // downloads, slow consumers), so without a per-request deadline that timeout bounds
                // each read instead: only a stalled body fails.
                deadline.CancelAfter(Timeout.InfiniteTimeSpan);
                readTimeout = _httpClient.Timeout;
            }
            var response = new RestStreamResponse(
                httpResponse,
                new DeadlineReadStream(content, deadline, readTimeout, _timeProvider)
            );
            httpResponse = null;
            deadline = null;
            return response;
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            try
            {
                try
                {
                    httpResponse?.Dispose();
                }
                catch when (failed) { }
            }
            finally
            {
                deadline?.Dispose();
            }
        }
    }

    public async Task<Stream> DownloadStreamAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        // Fix #3: Guard against use after disposal.
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Fix #1: Wrap both the response and the content stream so the HttpResponseMessage
        // is disposed when the caller disposes the returned stream, preventing a resource leak.
        var response = await OpenResponseCoreAsync(request, useRetry: false, cancellationToken).ConfigureAwait(false);
        if ((int)response.StatusCode is < 200 or >= 300)
        {
            var statusCode = response.StatusCode;
            try
            {
                response.Dispose();
            }
            catch { }
            throw new HttpRequestException($"Response status code does not indicate success: {(int)statusCode} ({statusCode}).");
        }
        return new ResponseStream(response.Content, response);
    }

    private static bool HasRequestTimeout(RestRequest request) =>
        request.Timeout is { } requested && requested != Timeout.InfiniteTimeSpan;

    private CancellationTokenSource CreateDeadline(RestRequest request, CancellationToken cancellationToken)
    {
        var timeout = _httpClient.Timeout;
        if (
            request.Timeout is { } requested
            && requested != Timeout.InfiniteTimeSpan
            && (timeout == Timeout.InfiniteTimeSpan || requested < timeout)
        )
            timeout = requested;
        var deadline = LinkedDeadlineSource.Create(_timeProvider, cancellationToken);
        deadline.CancelAfter(timeout);
        return deadline;
    }

    private async Task<HttpResponseMessage> SendBufferedAsync(RestRequest request, CancellationToken cancellationToken)
    {
        using var deadline = CreateDeadline(request, cancellationToken);
        return await SendAsync(request, bufferBody: true, deadline.Token).ConfigureAwait(false);
    }

    // Fix #2: Do NOT use `using` on the HttpRequestMessage here. When a retry policy is
    // active, the same HttpContent instance must survive across multiple send attempts.
    // The HttpRequestMessage (and its content) is manually disposed after the response
    // is received. HttpContent is not re-sent once consumed, so each attempt in the retry
    // loop calls BuildHttpRequest to produce a fresh HttpRequestMessage.
    private async Task<HttpResponseMessage> SendAsync(RestRequest request, bool bufferBody, CancellationToken cancellationToken)
    {
        var httpRequest = BuildHttpRequest(request);

        try
        {
            var authenticator = request.Authenticator ?? Options.Authenticator;
            if (authenticator is not null)
                await authenticator.AuthenticateAsync(httpRequest);

            await Middleware.ProcessRequestAsync(httpRequest);

            if (
                httpRequest.Options.TryGetValue(new HttpRequestOptionsKey<string>("ApiKeyParam"), out var apiKeyParam)
                && httpRequest.Options.TryGetValue(new HttpRequestOptionsKey<string>("ApiKeyValue"), out var apiKeyValue)
            )
            {
                var uriBuilder = new UriBuilder(httpRequest.RequestUri!);
                var existing = uriBuilder.Query.TrimStart('?');
                var separator = string.IsNullOrEmpty(existing) ? string.Empty : "&";
                uriBuilder.Query =
                    $"{existing}{separator}{Uri.EscapeDataString(apiKeyParam)}={Uri.EscapeDataString(apiKeyValue)}";
                httpRequest.RequestUri = uriBuilder.Uri;
            }

            var httpResponse = await _httpClient
                .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                if (bufferBody)
                    await BufferBodyAsync(httpResponse, request.Method, cancellationToken).ConfigureAwait(false);

                await Middleware.ProcessResponseAsync(httpResponse);
                return httpResponse;
            }
            catch
            {
                try
                {
                    httpResponse.Dispose();
                }
                catch { }
                throw;
            }
        }
        finally
        {
            // Dispose the request wrapper (but NOT the content — HttpContent lifetime is
            // managed by the caller's RestRequest and must survive retries).
            httpRequest.Content = null;
            httpRequest.Dispose();
        }
    }

    private async Task BufferBodyAsync(HttpResponseMessage httpResponse, HttpMethod method, CancellationToken cancellationToken)
    {
        if (HasNoBody(httpResponse, method))
            return;

        try
        {
            await httpResponse.Content.LoadIntoBufferAsync(_maxResponseBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            // The status and headers of a response whose body is over the cap stay readable, by the
            // middleware too: an empty body stands in, and BuildResponseAsync reports the refusal.
            var refused = httpResponse.Content;
            var empty = new ByteArrayContent([]);
            foreach (var (name, values) in refused.Headers)
            {
                if (!name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                    empty.Headers.TryAddWithoutValidation(name, values);
            }

            httpResponse.Content = empty;
            refused.Dispose();
            RefusedBodies.Add(httpResponse, ex);
        }
    }

    private HttpRequestMessage BuildHttpRequest(RestRequest request)
    {
        var uri = BuildUri(request);
        var httpRequest = new HttpRequestMessage(request.Method, uri);

        if (request.BodyBytes is not null && request.BodyContentType is not null)
        {
            var content = new ByteArrayContent(request.BodyBytes);
            content.Headers.TryAddWithoutValidation("Content-Type", request.BodyContentType);
            httpRequest.Content = content;
        }

        foreach (var (key, value) in request.Headers)
            httpRequest.Headers.TryAddWithoutValidation(key, value);

        return httpRequest;
    }

    private Uri BuildUri(RestRequest request)
    {
        var resource = AppendQuery(request.Resource, request.QueryParameters);

        // An absolute resource wins over BaseUrl. Concatenating them would produce nonsense
        // like "https://api.example.com/https://other.example.com/thing".
        if (Options.BaseUrl is not null && !Uri.IsWellFormedUriString(resource, UriKind.Absolute))
        {
            var baseUrl = Options.BaseUrl.ToString().TrimEnd('/');
            return new Uri($"{baseUrl}/{resource.TrimStart('/')}");
        }

        return new Uri(resource);
    }

    private static string AppendQuery(string resource, Dictionary<string, string> queryParameters)
    {
        if (queryParameters.Count == 0)
            return resource;

        var queryString = string.Join(
            '&',
            queryParameters.Select(kvp => $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(kvp.Value)}")
        );

        // The query belongs before the fragment; appending blindly would bury it inside one.
        var fragmentIndex = resource.IndexOf('#');
        var head = fragmentIndex < 0 ? resource : resource[..fragmentIndex];
        var fragment = fragmentIndex < 0 ? string.Empty : resource[fragmentIndex..];
        var separator = head.Contains('?') ? '&' : '?';

        return $"{head}{separator}{queryString}{fragment}";
    }

    private static bool HasNoBody(HttpResponseMessage httpResponse, HttpMethod method) =>
        method == HttpMethod.Head || httpResponse.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotModified;

    private static async Task<RestResponse> BuildResponseAsync(HttpResponseMessage httpResponse, HttpMethod method)
    {
        RefusedBodies.TryGetValue(httpResponse, out var refusal);

        byte[]? rawBytes = null;
        string? content = null;
        if (HasNoBody(httpResponse, method))
        {
            // Reading would refuse a Content-Length above Int32.MaxValue, which here describes the resource.
            rawBytes = [];
            content = string.Empty;
        }
        else if (refusal is null)
        {
            rawBytes = await httpResponse.Content.ReadAsByteArrayAsync();
            content = (TryGetEncoding(httpResponse) ?? Encoding.UTF8).GetString(rawBytes);
        }

        // Fix #6: Use GroupBy to correctly handle duplicate header names instead of
        // ToDictionary which would throw on collision.
        var headers = httpResponse
            .Headers.Concat(httpResponse.Content.Headers)
            .GroupBy(h => h.Key)
            .ToDictionary(g => g.Key, g => g.SelectMany(h => h.Value));

        return new RestResponse
        {
            StatusCode = httpResponse.StatusCode,
            Content = content,
            RawBytes = rawBytes,
            Headers = headers,
            ContentType = httpResponse.Content.Headers.ContentType?.MediaType,
            ResponseUri = httpResponse.RequestMessage?.RequestUri,
            ErrorMessage = refusal?.Message,
            ErrorException = refusal,
        };
    }

    private static Encoding? TryGetEncoding(HttpResponseMessage httpResponse)
    {
        var charSet = httpResponse.Content.Headers.ContentType?.CharSet;
        if (string.IsNullOrEmpty(charSet))
            return null;

        try
        {
            return Encoding.GetEncoding(charSet);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _httpClient.Dispose();
    }

    // Fix #1: Wraps a content stream together with its owning HttpResponseMessage so that
    // when the caller disposes the stream the response is also disposed, releasing the
    // underlying connection back to the pool and freeing unmanaged resources.
    private sealed class ResponseStream(Stream inner, RestStreamResponse response) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.WriteAsync(buffer, offset, count, cancellationToken);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.WriteAsync(buffer, cancellationToken);

        public override int ReadByte() => inner.ReadByte();

        public override void WriteByte(byte value) => inner.WriteByte(value);

        public override IAsyncResult BeginRead(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state) =>
            inner.BeginRead(buffer, offset, count, callback, state);

        public override int EndRead(IAsyncResult asyncResult) => inner.EndRead(asyncResult);

        public override IAsyncResult BeginWrite(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state) =>
            inner.BeginWrite(buffer, offset, count, callback, state);

        public override void EndWrite(IAsyncResult asyncResult) => inner.EndWrite(asyncResult);

        protected override void Dispose(bool disposing)
        {
            try
            {
                if (disposing)
                    response.Dispose();
            }
            finally
            {
                base.Dispose(disposing);
            }
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await response.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await base.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
