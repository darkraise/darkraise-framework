using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using System.Text.Json;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;
using Darkraise.Net.Http.Serialization;

namespace Darkraise.Net.Http;

public sealed class RestClient : IRestClient
{
    private readonly HttpClient _httpClient;
    private readonly JsonContentSerializer _serializer;
    private readonly RetryPolicy? _retryPolicy;
    private bool _disposed;

    public RestClientOptions Options { get; }
    public MiddlewarePipeline Middleware { get; } = new();

    public RestClient(RestClientOptions? options = null)
    {
        Options = options ?? new RestClientOptions();

        var handler = new HttpClientHandler();

        if (Options.Proxy is not null)
            handler.Proxy = Options.Proxy;

        if (!Options.FollowRedirects)
            handler.AllowAutoRedirect = false;
        else
            handler.MaxAutomaticRedirections = Options.MaxRedirects;

        if (Options.AutoDecompress)
            handler.AutomaticDecompression = DecompressionMethods.All;

        _httpClient = new HttpClient(handler) { Timeout = Options.Timeout };

        if (!string.IsNullOrEmpty(Options.UserAgent))
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(Options.UserAgent);

        foreach (var (key, value) in Options.DefaultHeaders)
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(key, value);

        _serializer = new JsonContentSerializer(Options.JsonSerializerOptions);
        _retryPolicy = Options.Retry is not null ? new RetryPolicy(Options.Retry) : null;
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
                ? await _retryPolicy.ExecuteAsync(() => SendAsync(request, cancellationToken), cancellationToken)
                : await SendAsync(request, cancellationToken);

            try
            {
                return await BuildResponseAsync(httpResponse);
            }
            finally
            {
                httpResponse.Dispose();
            }
        }
        catch (TaskCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new RestResponse
            {
                StatusCode = HttpStatusCode.InternalServerError,
                ErrorMessage = ex.Message,
                ErrorException = ex,
            };
        }
    }

    [RequiresUnreferencedCode(
        "Deserializing the response uses reflection-based JSON; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Deserializing the response uses reflection-based JSON which requires runtime code generation.")]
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

        HttpResponseMessage httpResponse = _retryPolicy is not null
            ? await _retryPolicy.ExecuteAsync(() => SendAsync(request, cancellationToken), cancellationToken)
            : await SendAsync(request, cancellationToken);

        try
        {
            var content = await httpResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return new RestStreamResponse(httpResponse, content);
        }
        catch
        {
            httpResponse.Dispose();
            throw;
        }
    }

    public async Task<Stream> DownloadStreamAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        // Fix #3: Guard against use after disposal.
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Fix #1: Wrap both the response and the content stream so the HttpResponseMessage
        // is disposed when the caller disposes the returned stream, preventing a resource leak.
        var httpResponse = await SendAsync(request, cancellationToken);

        if (!httpResponse.IsSuccessStatusCode)
        {
            var statusCode = httpResponse.StatusCode;
            httpResponse.Dispose();
            throw new HttpRequestException($"Response status code does not indicate success: {(int)statusCode} ({statusCode}).");
        }

        var contentStream = await httpResponse.Content.ReadAsStreamAsync(cancellationToken);
        return new ResponseStream(contentStream, httpResponse);
    }

    // Fix #2: Do NOT use `using` on the HttpRequestMessage here. When a retry policy is
    // active, the same HttpContent instance must survive across multiple send attempts.
    // The HttpRequestMessage (and its content) is manually disposed after the response
    // is received. HttpContent is not re-sent once consumed, so each attempt in the retry
    // loop calls BuildHttpRequest to produce a fresh HttpRequestMessage.
    private async Task<HttpResponseMessage> SendAsync(RestRequest request, CancellationToken cancellationToken)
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

            CancellationTokenSource? cts = request.Timeout.HasValue
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : null;

            if (cts is not null)
                cts.CancelAfter(request.Timeout!.Value);

            try
            {
                var token = cts?.Token ?? cancellationToken;
                var httpResponse = await _httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, token);
                await Middleware.ProcessResponseAsync(httpResponse);
                return httpResponse;
            }
            finally
            {
                cts?.Dispose();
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

    private static string AppendQuery(string resource, IReadOnlyCollection<KeyValuePair<string, string>> queryParameters)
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

    private static async Task<RestResponse> BuildResponseAsync(HttpResponseMessage httpResponse)
    {
        var rawBytes = await httpResponse.Content.ReadAsByteArrayAsync();
        var encoding = TryGetEncoding(httpResponse) ?? Encoding.UTF8;
        var content = encoding.GetString(rawBytes);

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
    private sealed class ResponseStream(Stream inner, HttpResponseMessage response) : Stream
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
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            response.Dispose();
            await base.DisposeAsync();
        }
    }
}
