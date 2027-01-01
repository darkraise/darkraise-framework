using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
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
    private readonly TimeSpan _timeout;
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

    // The provider drives every wait: a request's deadline, each read of a streamed body and the pauses between attempts.
    internal RestClient(RestClientOptions? options, TimeProvider timeProvider)
        : this(options, timeProvider, CreateTransport(options ?? new RestClientOptions())) { }

    internal RestClient(RestClientOptions? options, TimeProvider timeProvider, HttpMessageHandler handler)
    {
        _timeProvider = timeProvider;
        Options = options ?? new RestClientOptions();
        _maxResponseBytes = Options.MaxResponseBytes;
        _timeout = Options.Timeout;

        try
        {
            if (Options.MaxResponseBytes is < 1 or > int.MaxValue)
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    Options.MaxResponseBytes,
                    "MaxResponseBytes must be between 1 and Int32.MaxValue."
                );

            if (!IsTimeout(_timeout))
                throw new ArgumentOutOfRangeException(nameof(options), _timeout, TimeoutRule);

            foreach (var (key, value) in Options.DefaultHeaders)
                HeaderLines.ThrowIfBroken(key, value, nameof(options));

            // Every attempt has a deadline of its own, on the client's clock.
            _httpClient = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };

            if (
                !string.IsNullOrEmpty(Options.UserAgent)
                && !Options.DefaultHeaders.Keys.Contains("User-Agent", StringComparer.OrdinalIgnoreCase)
            )
                _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(Options.UserAgent);

            foreach (var (key, value) in Options.DefaultHeaders)
                _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(key, value);

            _serializer = new JsonContentSerializer(Options.JsonSerializerOptions, Options.TypeInfoResolver);
            _retryPolicy = Options.Retry is not null ? new RetryPolicy(Options.Retry, timeProvider) : null;
        }
        catch
        {
            handler.Dispose();
            throw;
        }
    }

    /// <summary>
    /// What a client sends through. Redirects are followed by <see cref="RedirectHandler"/>: the handler of .NET would carry an
    /// API key in a header, or a cookie, to whatever host a response names.
    /// </summary>
    internal static HttpMessageHandler CreateTransport(RestClientOptions options)
    {
        var handler = CreateHandler(options);
        if (!options.FollowRedirects)
            return handler;

        handler.AllowAutoRedirect = false;
        return new RedirectHandler(handler, options.MaxRedirects);
    }

    internal static SocketsHttpHandler CreateHandler(RestClientOptions options)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = options.PooledConnectionLifetime,
            UseCookies = options.UseCookies,
            PlaintextStreamFilter = (context, _) =>
                ValueTask.FromResult(
                    context.NegotiatedHttpVersion.Major == 1 ? new Http10Stream(context.PlaintextStream) : context.PlaintextStream
                ),
        };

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
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            HttpResponseMessage httpResponse = _retryPolicy is not null
                ? await _retryPolicy
                    .ExecuteAsync(request, () => SendBufferedAsync(request, cancellationToken), cancellationToken)
                    .ConfigureAwait(false)
                : await SendBufferedAsync(request, cancellationToken).ConfigureAwait(false);

            var failed = false;
            try
            {
                return await BuildResponseAsync(httpResponse, request.Method).ConfigureAwait(false);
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
    /// A malformed body becomes a failed <see cref="RestResponse{T}"/>, and so does an empty one. Only a 204, a 205 and a
    /// successful answer to HEAD, which have none, stay successful with <see cref="RestResponse{T}.Data"/> at its default. A
    /// <typeparamref name="T"/> that
    /// <see cref="RestClientOptions.TypeInfoResolver"/> does not list, where reflection is off (NativeAOT), throws
    /// <see cref="NotSupportedException"/>.
    /// </remarks>
    public async Task<RestResponse<T>> ExecuteAsync<T>(RestRequest request, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var response = await ExecuteAsync(request, cancellationToken).ConfigureAwait(false);

        T? data = default;
        if (response.IsSuccessful && response.Content is { } text && !(text.Length == 0 && MayBeEmpty(response, request.Method)))
        {
            try
            {
                data = _serializer.Deserialize<T>(text);
            }
            catch (JsonException ex)
            {
                return new RestResponse<T>
                {
                    StatusCode = response.StatusCode,
                    Content = response.Content,
                    RawBytes = response.RawBytes,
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

    /// <summary>Whether a successful response has no body by definition, so that a missing one is no failure.</summary>
    private static bool MayBeEmpty(RestResponse response, HttpMethod method) =>
        method == HttpMethod.Head || response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.ResetContent;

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
        var timeout = TimeoutOf(request);
        CancellationTokenSource? deadline = null;
        HttpResponseMessage? httpResponse = null;
        var failed = false;
        try
        {
            async Task<HttpResponseMessage> SendAttemptAsync()
            {
                deadline?.Dispose();
                var current = CreateDeadline(timeout, cancellationToken);
                deadline = current;
                return await WithinAsync(
                        SendAsync(request, bufferBody: false, current.Token),
                        current,
                        timeout,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            httpResponse =
                useRetry && _retryPolicy is not null
                    ? await _retryPolicy.ExecuteAsync(request, SendAttemptAsync, cancellationToken).ConfigureAwait(false)
                    : await SendAttemptAsync().ConfigureAwait(false);
            var content = await WithinAsync(
                    httpResponse.Content.ReadAsStreamAsync(deadline!.Token),
                    deadline,
                    timeout,
                    cancellationToken
                )
                .ConfigureAwait(false);
            var readTimeout = Timeout.InfiniteTimeSpan;
            if (request.Timeout is null)
            {
                // A caller-owned stream can legitimately outlive the client-wide timeout (large
                // downloads, slow consumers), so without a per-request deadline that timeout bounds
                // each read instead: only a stalled body fails.
                deadline.CancelAfter(Timeout.InfiniteTimeSpan);
                readTimeout = _timeout;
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
        ObjectDisposedException.ThrowIf(_disposed, this);

        // The returned stream owns the response, so that disposing it gives the connection back.
        var response = await OpenResponseCoreAsync(request, useRetry: false, cancellationToken).ConfigureAwait(false);
        if ((int)response.StatusCode is < 200 or >= 300)
        {
            var statusCode = response.StatusCode;
            try
            {
                response.Dispose();
            }
            catch { }
            throw new HttpRequestException(
                $"Response status code does not indicate success: {(int)statusCode} ({statusCode}).",
                null,
                statusCode
            );
        }
        return new ResponseStream(response.Content, response);
    }

    private const string TimeoutRule = "A timeout must be infinite, or above zero and at most Int32.MaxValue milliseconds.";

    private static bool IsTimeout(TimeSpan timeout) =>
        timeout == Timeout.InfiniteTimeSpan
        || (timeout > TimeSpan.Zero && timeout <= TimeSpan.FromMilliseconds((long)int.MaxValue));

    /// <summary>The request's timeout, longer or shorter than the client's, or else that of the client.</summary>
    private TimeSpan TimeoutOf(RestRequest request)
    {
        if (request.Timeout is not { } requested)
            return _timeout;

        if (!IsTimeout(requested))
            throw new ArgumentOutOfRangeException(nameof(request), requested, TimeoutRule);
        return requested;
    }

    private CancellationTokenSource CreateDeadline(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = LinkedDeadlineSource.Create(_timeProvider, cancellationToken);
        deadline.CancelAfter(timeout);
        return deadline;
    }

    /// <summary>Awaits a part of an attempt, and says so when it was the deadline that ended it and not the caller.</summary>
    private static async Task<T> WithinAsync<T>(
        Task<T> work,
        CancellationTokenSource deadline,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await work.ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
            when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            var message = string.Create(
                CultureInfo.InvariantCulture,
                $"The request timed out after {timeout.TotalSeconds} seconds."
            );
            throw new TaskCanceledException(message, new TimeoutException(message, ex), ex.CancellationToken);
        }
    }

    private async Task<HttpResponseMessage> SendBufferedAsync(RestRequest request, CancellationToken cancellationToken)
    {
        var timeout = TimeoutOf(request);
        using var deadline = CreateDeadline(timeout, cancellationToken);
        return await WithinAsync(SendAsync(request, bufferBody: true, deadline.Token), deadline, timeout, cancellationToken)
            .ConfigureAwait(false);
    }

    // One attempt. Each builds a message of its own, because .NET sends none twice; the token is that of its deadline.
    private async Task<HttpResponseMessage> SendAsync(RestRequest request, bool bufferBody, CancellationToken cancellationToken)
    {
        var httpRequest = BuildHttpRequest(request);

        try
        {
            await AuthenticateAsync(request, httpRequest, cancellationToken).ConfigureAwait(false);
            await Middleware.ProcessRequestAsync(httpRequest).ConfigureAwait(false);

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

            HeaderLines.ThrowIfBroken(httpRequest, nameof(request));

            var httpResponse = await _httpClient
                .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            // A 429 of the first server says that nothing was done; every other answer says that the request arrived.
            var wasRefused = httpResponse.StatusCode == HttpStatusCode.TooManyRequests && !RedirectHandler.IsActedOn(httpRequest);
            try
            {
                if (bufferBody)
                    await BufferBodyAsync(httpResponse, request.Method, cancellationToken).ConfigureAwait(false);

                await Middleware.ProcessResponseAsync(httpResponse).ConfigureAwait(false);
                return httpResponse;
            }
            catch (Exception ex)
            {
                // A connection that a middleware could not open says nothing about this request, which has its answer.
                if (ex is HttpRequestException && !wasRefused)
                    ex.Data[RedirectHandler.WasActedOnData] = true;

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
            // The body is not disposed with the message: a server may answer before it has read all of it, and the transport
            // then still writes.
            httpRequest.Content = null;
            httpRequest.Dispose();
        }
    }

    private async ValueTask AuthenticateAsync(
        RestRequest request,
        HttpRequestMessage httpRequest,
        CancellationToken cancellationToken
    )
    {
        var authenticator = request.Authenticator;
        if (
            authenticator is null
            && (Options.BaseUrl is not { } baseUrl || UriOrigin.MayCarryCredentials(baseUrl, httpRequest.RequestUri!))
        )
            authenticator = Options.Authenticator;
        if (authenticator is null)
            return;

        cancellationToken.ThrowIfCancellationRequested();
        var before = HeaderTexts(httpRequest);
        await AbandonableCall.WaitAsync(authenticator.AuthenticateAsync(httpRequest), cancellationToken).ConfigureAwait(false);

        string[] credentials =
        [
            .. HeaderTexts(httpRequest)
                .Where(header => !before.TryGetValue(header.Key, out var text) || text != header.Value)
                .Select(header => header.Key),
        ];
        httpRequest.Options.Set(RedirectHandler.CredentialHeaders, credentials);
    }

    /// <summary>What the headers of the message and of its body hold, by name.</summary>
    private static Dictionary<string, string> HeaderTexts(HttpRequestMessage httpRequest)
    {
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in httpRequest.Headers.NonValidated)
            texts[name] = values.ToString();

        if (httpRequest.Content is { } content)
        {
            foreach (var (name, values) in content.Headers.NonValidated)
                texts[name] = $"{texts.GetValueOrDefault(name)}\n{values}";
        }

        return texts;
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
        catch (Exception ex) when (ex is InvalidDataException or (InvalidOperationException and not ObjectDisposedException))
        {
            // What the decompressors throw for a body that is not what its Content-Encoding says; Brotli's the second.
            throw new HttpRequestException(
                HttpRequestError.InvalidResponse,
                $"The response body could not be decompressed: {ex.Message}",
                ex
            );
        }
    }

    private HttpRequestMessage BuildHttpRequest(RestRequest request)
    {
        // Before they are added: .NET drops a name with a line break without a word.
        foreach (var (key, value) in request.Headers)
            HeaderLines.ThrowIfBroken(key, value, nameof(request));

        var uri = BuildUri(request);
        var httpRequest = new HttpRequestMessage(request.Method, uri);

        if (request.BodyBytes is not null)
        {
            var content = new ByteArrayContent(request.BodyBytes);
            if (request.BodyContentType is not null)
                content.Headers.TryAddWithoutValidation("Content-Type", request.BodyContentType);
            httpRequest.Content = content;
        }

        foreach (var (key, value) in request.Headers)
        {
            if (!httpRequest.Headers.TryAddWithoutValidation(key, value) && httpRequest.Content is { } body)
                SetContentHeader(body, key, value, keepType: HasBoundary(request.BodyContentType));
        }

        return httpRequest;
    }

    /// <summary>
    /// Gives the body a header that a request can not have, in place of the body's own of that name. A name that is no header
    /// name is dropped.
    /// </summary>
    private static void SetContentHeader(HttpContent content, string name, string value, bool keepType)
    {
        // The body gives its own length, and the type of one that is made of parts says where they end.
        if (
            name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
            || (keepType && name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
        )
            return;

        if (!content.Headers.TryAddWithoutValidation(name, value))
            return;

        content.Headers.Remove(name);
        content.Headers.TryAddWithoutValidation(name, value);
    }

    // Not with .NET's parser: it refuses types that servers read, such as one whose boundary holds a slash and no quotes.
    private static bool HasBoundary(string? contentType) =>
        contentType is not null
        && contentType.AsSpan().TrimStart().StartsWith("multipart/", StringComparison.OrdinalIgnoreCase)
        && contentType
            .Split(';')
            .Skip(1)
            .Select(parameter => parameter.Split('=', 2, StringSplitOptions.TrimEntries))
            .Any(parts =>
                parts is [var name, var value]
                && name.Equals("boundary", StringComparison.OrdinalIgnoreCase)
                && value.Trim('"').Length > 0
            );

    private Uri BuildUri(RestRequest request)
    {
        var resource = AppendQuery(request.Resource, request.QueryParameters);

        // An absolute resource wins over BaseUrl. Concatenating them would produce nonsense
        // like "https://api.example.com/https://other.example.com/thing". Only these two schemes count: a resource
        // may hold a colon, as "documents:commit" does, and one that begins like a URL never goes to BaseUrl.
        if (
            Options.BaseUrl is not null
            && !resource.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !resource.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        )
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
            rawBytes = await httpResponse.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            content = ReadText(rawBytes, GetEncoding(httpResponse));
        }

        // Grouped, because a name can stand in both collections, and in either in another case.
        var headers = httpResponse
            .Headers.Concat(httpResponse.Content.Headers)
            .GroupBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.SelectMany(h => h.Value), StringComparer.OrdinalIgnoreCase);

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

    private static string ReadText(byte[] bytes, Encoding encoding)
    {
        ReadOnlySpan<byte> text = bytes;
        var preamble = encoding.Preamble;
        return encoding.GetString(text.StartsWith(preamble) ? text[preamble.Length..] : text);
    }

    /// <summary>The encoding the response names, or UTF-8 when it names none, or one that .NET does not know or refuses.</summary>
    private static Encoding GetEncoding(HttpResponseMessage httpResponse)
    {
        var charSet = httpResponse.Content.Headers.ContentType?.CharSet;
        if (charSet is ['"', .. var quoted, '"'])
            charSet = quoted;
        if (string.IsNullOrEmpty(charSet))
            return Encoding.UTF8;

        try
        {
            return Encoding.GetEncoding(charSet);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.UTF8;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _httpClient.Dispose();
    }

    // Wraps a content stream together with its owning response, so that when the caller disposes
    // the stream the response is disposed too, and its connection goes back to the pool.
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
