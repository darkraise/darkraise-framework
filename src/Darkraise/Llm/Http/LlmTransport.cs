using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Logging;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Llm.Http;

/// <summary>Sends the requests of one client: with the key, the retries, the limits and the log.</summary>
internal sealed class LlmTransport : IDisposable
{
    private const string JsonType = "application/json";
    private const string HtmlType = "text/html";

    // What the name of a header may hold beside letters and digits (RFC 9110, section 5.6.2).
    private const string HeaderMarks = "!#$%&'*+-.^_`|~";

    private readonly RestClient _client;
    private readonly CancellationTokenSource _disposing = new();
    private readonly CancellationToken _whenDisposed;
    private readonly TimeProvider _clock;
    private readonly LlmRetryOptions _retry;
    private readonly ISimpleLogger? _logger;
    private readonly LlmProvider _provider;
    private readonly TimeSpan _timeout;
    private readonly long _maxResponseBytes;
    private volatile bool _disposed;

    /// <param name="provider">What is the same for every client of the provider.</param>
    /// <param name="options">The options, which are read here and never again.</param>
    /// <param name="clock">What drives every wait; null for the system's.</param>
    /// <param name="handler">What a test puts in the place of the network; null for the network.</param>
    /// <exception cref="ArgumentException">An option has a value that cannot work. The message never holds the key.</exception>
    internal LlmTransport(
        LlmProvider provider,
        LlmClientOptions options,
        TimeProvider? clock = null,
        HttpMessageHandler? handler = null
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        Validate(provider, options);

        _provider = provider;
        _whenDisposed = _disposing.Token;
        _clock = clock ?? TimeProvider.System;
        _logger = options.Logger;
        _timeout = options.Timeout;
        _maxResponseBytes = options.MaxResponseBytes;
        _retry = new LlmRetryOptions
        {
            MaxRetries = options.Retry.MaxRetries,
            BaseDelay = options.Retry.BaseDelay,
            MaxDelay = options.Retry.MaxDelay < RetryPolicy.LongestWait ? options.Retry.MaxDelay : RetryPolicy.LongestWait,
            RetryLostAnswers = options.Retry.RetryLostAnswers,
        };
        Errors = new ErrorReader(options.ApiKey);

        var headers = new Dictionary<string, string>(provider.Headers, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in options.Headers)
            headers[name] = value;
        foreach (var (name, value) in headers)
            ValidateHeader(name, value, options);
        var restOptions = new RestClientOptions
        {
            BaseUrl = options.BaseUrl ?? provider.BaseUrl,
            Timeout = options.Timeout,
            DefaultHeaders = headers,
            Proxy = options.Proxy,
            // A redirect would carry the prompt to another host.
            FollowRedirects = false,
            UseCookies = false,
            // Unpacking would hold back the pieces of a stream, and hide how large an answer becomes.
            AutoDecompress = false,
        };
        if (options.ApiKey.Length > 0)
            restOptions.Authenticator = provider.KeyHeader is { } header
                ? new ApiKeyAuthenticator(header, options.ApiKey)
                : new BearerTokenAuthenticator(options.ApiKey);

        _client = handler is null ? new RestClient(restOptions, _clock) : new RestClient(restOptions, _clock, handler);
    }

    /// <summary>What reads the provider's errors, for the events of a stream too.</summary>
    internal ErrorReader Errors { get; }

    /// <summary>The most bytes of one line of a stream.</summary>
    internal int MaxLineBytes => (int)Math.Min(_maxResponseBytes, ChatStreamReader.MaxLineBytes);

    /// <summary>Begins a call.</summary>
    /// <param name="model">The model, for the log; or null.</param>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    internal RetryBudget BeginCall(string? model)
    {
        ThrowIfDisposed();
        return new RetryBudget(_retry, model);
    }

    internal long GetTimestamp() => _clock.GetTimestamp();

    /// <summary>Makes a limit of time on the clock of the client. It runs from its <see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/> on.</summary>
    internal CancellationTokenSource CreateLimit() => new(Timeout.InfiniteTimeSpan, _clock);

    /// <summary>Makes what stops a part of a call: the caller, the disposal of the client, or a limit of its own.</summary>
    internal CancellationTokenSource Link(CancellationToken cancellationToken, CancellationToken limit = default) =>
        CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _whenDisposed, limit);

    /// <summary>Sends a request until the provider answers with a success or the budget is used up.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The address below that of the API, with its query.</param>
    /// <param name="body">The JSON, or null.</param>
    /// <param name="accept">The type of answer to ask for.</param>
    /// <param name="budget">The attempts of the call.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    internal async Task<OpenedAnswer> OpenAsync(
        HttpMethod method,
        string path,
        byte[]? body,
        string accept,
        RetryBudget budget,
        CancellationToken cancellationToken
    )
    {
        var request = new RestRequest(method, path)
        {
            Headers = { ["Accept"] = accept },
            BodyBytes = body,
            BodyContentType = body is null ? null : JsonType,
        };
        using var stop = Link(cancellationToken);
        while (true)
        {
            ThrowIfDisposed();
            LlmError error;
            RestStreamResponse? response = null;
            var wasSent = true;
            bool? advice = null;
            try
            {
                response = await _client.OpenResponseAsync(request, stop.Token).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 200 and < 300)
                    return new OpenedAnswer(response, null);

                await using (response.ConfigureAwait(false))
                {
                    error = await ReadErrorAsync(response, cancellationToken).ConfigureAwait(false);
                    if (bool.TryParse(Header(response, "x-should-retry"), out var helps))
                        advice = helps;
                }
            }
            catch (Exception exception) when (IsFailure(exception))
            {
                error = ToError(exception, cancellationToken);
                wasSent = exception is not HttpRequestException failure || !RetryPolicy.WasNeverSent(failure);
            }

            if (!await WaitToRepeatAsync(budget, error, wasSent, advice, cancellationToken).ConfigureAwait(false))
                return new OpenedAnswer(response, error);
        }
    }

    /// <summary>Sends a request whose answer is one JSON value, with the retries and the log of a whole call.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The address below that of the API, with its query.</param>
    /// <param name="body">The JSON, or null.</param>
    /// <param name="model">The model, for the log; or null.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    internal async Task<LlmResult<JsonElement>> SendAsync(
        HttpMethod method,
        string path,
        byte[]? body,
        string? model,
        CancellationToken cancellationToken
    )
    {
        var budget = BeginCall(model);
        var started = GetTimestamp();
        while (true)
        {
            var (opened, failure) = await OpenAsync(method, path, body, JsonType, budget, cancellationToken)
                .ConfigureAwait(false);
            if (failure is not null)
                return Failed(failure);

            LlmResult<JsonElement> read;
            var answer = opened!;
            await using (answer.ConfigureAwait(false))
                read = await ReadJsonAsync(answer, cancellationToken).ConfigureAwait(false);
            if (read.IsSuccessful)
            {
                LogAnswer(model, answer, started, usage: null);
                return read;
            }
            if (!await WaitToRepeatAsync(budget, read.Error, true, null, cancellationToken).ConfigureAwait(false))
                return Failed(read.Error);
        }

        LlmResult<JsonElement> Failed(LlmError error)
        {
            LogFailure(model, error, started);
            return new LlmResult<JsonElement> { Error = error };
        }
    }

    /// <summary>Reads a success as one JSON value.</summary>
    /// <returns>The value; or an error, also when the value tells of one.</returns>
    internal async Task<LlmResult<JsonElement>> ReadJsonAsync(RestStreamResponse answer, CancellationToken cancellationToken)
    {
        try
        {
            if (IsHtml(answer))
                return await FailedAsync("The answer is a web page and not that of the provider's API.").ConfigureAwait(false);

            using var stop = Link(cancellationToken);
            using var body = new MemoryStream();
            await Cap(answer).CopyToAsync(body, stop.Token).ConfigureAwait(false);
            var json = WithoutBom(body.GetBuffer().AsMemory(0, (int)body.Length));
            JsonElement value;
            try
            {
                value = JsonText.Parse(json.Span);
            }
            catch (JsonException exception)
            {
                return Failed(NotJson(exception), json.Span[..Math.Min(json.Length, Errors.BytesToRead)]);
            }

            return ErrorReader.HasError(value)
                ? new LlmResult<JsonElement> { Error = WithHeadersOf(answer, Errors.Read(value, (int)answer.StatusCode)) }
                : new LlmResult<JsonElement> { Value = value };
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            return new LlmResult<JsonElement> { Error = WithHeadersOf(answer, ToError(exception, cancellationToken)) };
        }

        async Task<LlmResult<JsonElement>> FailedAsync(string message)
        {
            var start = await ReadStartAsync(answer, cancellationToken).ConfigureAwait(false);
            return Failed(message, start.Span);
        }

        LlmResult<JsonElement> Failed(string message, ReadOnlySpan<byte> start) =>
            new()
            {
                Error = WithHeadersOf(
                    answer,
                    Errors.Redact(
                        new LlmError(LlmErrorKind.InvalidResponse, message)
                        {
                            StatusCode = (int)answer.StatusCode,
                            Body = Encoding.UTF8.GetString(start),
                        }
                    )
                ),
            };
    }

    /// <summary>Waits until the request may be sent again.</summary>
    /// <returns>False when the error is final.</returns>
    internal async Task<bool> WaitToRepeatAsync(
        RetryBudget budget,
        LlmError error,
        bool wasSent,
        bool? advice,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (budget.TakeNext(error, wasSent, advice) is not { } wait)
            return false;

        Log(
            LogLevel.Warning,
            $"{Name(budget.Model)}: {Describe(error)}; retry {budget.Retries} of {budget.MaxRetries} in {wait.TotalSeconds:0.###} s"
        );
        using var stop = Link(cancellationToken);
        try
        {
            await Task.Delay(wait, _clock, stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            throw;
        }
        return true;
    }

    /// <summary>The body of an answer, which fails when it passes the limit of the client.</summary>
    internal Stream Cap(RestStreamResponse answer) => new CappedStream(answer.Content, _maxResponseBytes);

    /// <summary>Whether an answer is one JSON value, whatever was asked for.</summary>
    internal static bool IsJson(RestStreamResponse answer) => HasType(answer, JsonType);

    /// <summary>Whether an answer is a web page, such as that of a proxy, and so not the provider's.</summary>
    internal static bool IsHtml(RestStreamResponse answer) => HasType(answer, HtmlType);

    /// <summary>Whether an exception is a failure that belongs into an <see cref="LlmError"/>. All others are passed on.</summary>
    /// <remarks>What a client meets that was disposed during the call is one too, for <see cref="ToError"/> to say so.</remarks>
    internal bool IsFailure(Exception exception) =>
        _disposed
        || exception
            is OperationCanceledException
                or HttpRequestException
                or IOException
                or InvalidDataException
                or JsonException;

    /// <summary>Makes the error of an exception that <see cref="IsFailure"/> accepts.</summary>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed during the call.</exception>
    internal LlmError ToError(Exception exception, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return Errors.Redact(
            exception switch
            {
                OperationCanceledException => new LlmError(
                    LlmErrorKind.Timeout,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The provider was silent for longer than {_timeout.TotalSeconds} seconds."
                    )
                ),
                HttpRequestException { InnerException: { } inner }
                    when !exception.Message.Contains(inner.Message, StringComparison.Ordinal) => new LlmError(
                    LlmErrorKind.Connection,
                    $"{exception.Message} {inner.Message}"
                ),
                HttpRequestException => new LlmError(LlmErrorKind.Connection, exception.Message),
                IOException => new LlmError(LlmErrorKind.Interrupted, $"The answer broke off: {exception.Message}"),
                JsonException json => new LlmError(LlmErrorKind.InvalidResponse, NotJson(json)),
                _ => new LlmError(LlmErrorKind.InvalidResponse, exception.Message),
            }
        );
    }

    /// <summary>Adds what the headers of an answer say to its error.</summary>
    internal LlmError WithHeadersOf(RestStreamResponse answer, LlmError error) =>
        error with
        {
            RequestId = RequestIdOf(answer) ?? error.RequestId,
            RetryAfter = RetryAfterOf(answer) ?? error.RetryAfter,
        };

    /// <summary>The provider's id of the request, or null. The key is not in it.</summary>
    internal string? RequestIdOf(RestStreamResponse answer)
    {
        var id = Header(answer, "request-id") ?? Header(answer, "x-request-id") ?? Header(answer, "X-Generation-Id");
        return ErrorReader.IsRequestId(id) ? Errors.Redact(id) : null;
    }

    /// <summary>Writes the line of a call that gave an answer.</summary>
    internal void LogAnswer(string? model, RestStreamResponse answer, long started, TokenUsage? usage)
    {
        var tokens = usage is null
            ? ""
            : string.Create(CultureInfo.InvariantCulture, $", {usage.InputTokens} tokens in and {usage.OutputTokens} out");
        Log(
            LogLevel.Debug,
            $"{Name(model)}: HTTP {(int)answer.StatusCode}, request {RequestIdOf(answer) ?? "without an id"}, {MillisecondsSince(started)} ms{tokens}"
        );
    }

    /// <summary>Writes the line of a call that failed.</summary>
    internal void LogFailure(string? model, LlmError error, long started) =>
        Log(LogLevel.Warning, $"{Name(model)}: failed after {MillisecondsSince(started)} ms: {Describe(error)}");

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _disposing.Cancel();
        _client.Dispose();
        _disposing.Dispose();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, _provider.Client);

    private static void Validate(LlmProvider provider, LlmClientOptions options)
    {
        if (string.IsNullOrEmpty(options.ApiKey) && provider.NeedsKey)
            throw new ArgumentException($"{nameof(options.ApiKey)} is empty, and the provider needs a key.", nameof(options));
        ThrowIfNull(options.ApiKey, nameof(options.ApiKey), options);
        ThrowIfNull(options.Model, nameof(options.Model), options);
        ThrowIfNull(options.EmbeddingModel, nameof(options.EmbeddingModel), options);
        ThrowIfNull(options.Retry, nameof(options.Retry), options);
        ThrowIfNull(options.Headers, nameof(options.Headers), options);
        if (options.ApiKey.Any(character => character is < '!' or > '~'))
            throw new ArgumentException(
                $"{nameof(options.ApiKey)} holds white space, a control character or a letter outside ASCII.",
                nameof(options)
            );
        var url = options.BaseUrl ?? provider.BaseUrl;
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException($"{nameof(options.BaseUrl)} is no absolute http or https address.", nameof(options));
        if (url.Query.Length > 0 || url.Fragment.Length > 0)
            throw new ArgumentException(
                $"{nameof(options.BaseUrl)} has a query or a fragment, behind which no path can be added.",
                nameof(options)
            );
        if (
            options.Timeout != Timeout.InfiniteTimeSpan
            && (options.Timeout <= TimeSpan.Zero || options.Timeout.TotalMilliseconds > int.MaxValue)
        )
            throw new ArgumentException(
                $"{nameof(options.Timeout)} is neither infinite nor above zero and at most Int32.MaxValue milliseconds.",
                nameof(options)
            );
        if (options.MaxResponseBytes is < 1 or > int.MaxValue)
            throw new ArgumentException(
                $"{nameof(options.MaxResponseBytes)} is not between 1 and Int32.MaxValue.",
                nameof(options)
            );
        if (options.Retry.MaxRetries < 0 || options.Retry.BaseDelay < TimeSpan.Zero || options.Retry.MaxDelay < TimeSpan.Zero)
            throw new ArgumentException($"A value of {nameof(options.Retry)} is negative.", nameof(options));
    }

    private static void ThrowIfNull(object? value, string name, LlmClientOptions options)
    {
        if (value is null)
            throw new ArgumentException($"{name} is null.", nameof(options));
    }

    // The HTTP client leaves out a header with a wrong name without a word, and fails every request over a wrong value.
    private static void ValidateHeader(string name, string? value, LlmClientOptions options)
    {
        if (name.Length == 0 || !name.All(character => char.IsAsciiLetterOrDigit(character) || HeaderMarks.Contains(character)))
            throw new ArgumentException($"There can be no header with the name '{name}'.", nameof(options));
        if (value is null || value.Any(character => character is (< ' ' and not '\t') or > '~'))
            throw new ArgumentException(
                $"The value of the header {name} is null, or holds a control character or a letter outside ASCII.",
                nameof(options)
            );
    }

    private async Task<LlmError> ReadErrorAsync(RestStreamResponse response, CancellationToken cancellationToken)
    {
        var start = await ReadStartAsync(response, cancellationToken).ConfigureAwait(false);
        return WithHeadersOf(response, Errors.Read((int)response.StatusCode, WithoutBom(start).Span));
    }

    // The status alone already says that it is an error, so a body that breaks off is read as far as it came.
    private async Task<ReadOnlyMemory<byte>> ReadStartAsync(RestStreamResponse response, CancellationToken cancellationToken)
    {
        using var stop = Link(cancellationToken);
        var buffer = new byte[Errors.BytesToRead];
        var length = 0;
        try
        {
            while (length < buffer.Length)
            {
                var read = await response.Content.ReadAsync(buffer.AsMemory(length), stop.Token).ConfigureAwait(false);
                if (read == 0)
                    break;
                length += read;
            }
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
        }
        return buffer.AsMemory(0, length);
    }

    private TimeSpan? RetryAfterOf(RestStreamResponse response)
    {
        if (
            decimal.TryParse(
                Header(response, "retry-after-ms"),
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture,
                out var milliseconds
            )
        )
            return milliseconds < TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMillisecond
                ? TimeSpan.FromTicks((long)(milliseconds * TimeSpan.TicksPerMillisecond))
                : TimeSpan.MaxValue;
        var wished = Header(response, "Retry-After");
        // The clock of the provider can differ from that of this machine.
        var now = DateTimeOffset.TryParseExact(
            Header(response, "Date"),
            "r",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var sent
        )
            ? sent
            : _clock.GetUtcNow();
        var wait = RetryAfterHeader.Parse(wished, now);
        // Only the number 0 says to come back at once. A date that has passed says nothing any more.
        return wait == TimeSpan.Zero && !char.IsAsciiDigit(wished!.Trim()[0]) ? null : wait;
    }

    private static string? Header(RestStreamResponse response, string name) =>
        response.Headers.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;

    private static bool HasType(RestStreamResponse answer, string type) =>
        string.Equals(answer.ContentType, type, StringComparison.OrdinalIgnoreCase);

    private static ReadOnlyMemory<byte> WithoutBom(ReadOnlyMemory<byte> body) =>
        body.Span.StartsWith(Encoding.UTF8.Preamble) ? body[Encoding.UTF8.Preamble.Length..] : body;

    // Without the words of the parser: it quotes names of the answer shortened, so half a key in one would not be found again.
    private static string NotJson(JsonException exception) =>
        exception is { LineNumber: { } line, BytePositionInLine: { } position }
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"The answer is not the JSON it should be: line {line + 1}, byte {position + 1}."
            )
            : "The answer is not the JSON it should be.";

    private string Name(string? model) => model is null ? _provider.Name : $"{_provider.Name} {model}";

    private static string Describe(LlmError error) =>
        string.Concat(
            error.Kind.ToString(),
            error.StatusCode is { } status ? string.Create(CultureInfo.InvariantCulture, $", HTTP {status}") : "",
            error.RequestId is { } id ? $", request {id}" : ""
        );

    private string MillisecondsSince(long started) =>
        _clock.GetElapsedTime(started).TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture);

    private void Log(LogLevel level, FormattableString line)
    {
        if (_logger?.IsEnabled(level) == true)
            _logger.Log(level, FormattableString.Invariant(line));
    }
}

/// <summary>What the last attempt of a request came to.</summary>
/// <param name="Answer">
/// Of a success the answer with its body unread, which the caller disposes; of an error status what is left when the body was read:
/// the status and the headers; null when no answer came.
/// </param>
/// <param name="Error">The error, or null after a success.</param>
internal readonly record struct OpenedAnswer(RestStreamResponse? Answer, LlmError? Error);
