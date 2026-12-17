using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Net.JsonRpc;

/// <summary>
/// A JSON-RPC 2.0 peer over a pair of byte streams. It answers the requests and notifications the other side sends
/// through registered handlers, and sends requests and notifications of its own.
/// </summary>
/// <remarks>
/// <para>
/// Incoming requests run concurrently, each on the thread pool; notifications run one at a time on the read loop, in
/// arrival order, so a notification handler should be short. Every message is written whole under one writer lock and
/// flushed, as UTF-8 without a byte order mark.
/// </para>
/// <para>
/// Batches are not supported: an array is answered with one <c>-32600</c> error whose id is null. The Model Context
/// Protocol removed batching in its 2025-06-18 revision and the Language Server Protocol never used it.
/// </para>
/// <para>
/// Cancellation is a protocol matter left to the caller: cancelling <see cref="SendRequestAsync"/> stops the wait and
/// sends nothing, and a notification handler for <c>$/cancelRequest</c> or <c>notifications/cancelled</c> calls
/// <see cref="CancelIncomingRequest"/>.
/// </para>
/// <para>The connection does not own its streams: disposing it leaves them open.</para>
/// </remarks>
public sealed class JsonRpcConnection : IDisposable
{
    /// <summary>The default bound on the bytes of one incoming message: 64 MiB.</summary>
    public const int DefaultMaxMessageBytes = 64 * 1024 * 1024;

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowDuplicateProperties = false };

    private readonly Stream _output;
    private readonly JsonRpcFraming _framing;
    private readonly JsonRpcMessageReader _reader;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<string, Func<JsonRpcRequestContext, Task<JsonNode?>>> _requestHandlers = new(
        StringComparer.Ordinal
    );
    private readonly ConcurrentDictionary<string, Func<JsonNode?, CancellationToken, Task>> _notificationHandlers = new(
        StringComparer.Ordinal
    );
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly ConcurrentDictionary<string, IncomingRequest> _incoming = new(StringComparer.Ordinal);
    private Exception? _writeFailure;
    private long _nextId;
    private int _started;
    private volatile bool _closed;

    /// <summary>Creates a connection. Nothing is read until <see cref="RunAsync"/>.</summary>
    /// <param name="input">The stream messages are read from.</param>
    /// <param name="output">The stream messages are written to.</param>
    /// <param name="framing">How messages are delimited in both directions.</param>
    /// <param name="maxMessageBytes">
    /// The bound on the bytes of one incoming message. A longer message is skipped and answered with <c>-32600</c>.
    /// </param>
    public JsonRpcConnection(
        Stream input,
        Stream output,
        JsonRpcFraming framing = JsonRpcFraming.NewlineDelimited,
        int maxMessageBytes = DefaultMaxMessageBytes
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);
        _output = output;
        _framing = framing;
        _reader = new JsonRpcMessageReader(input, framing, maxMessageBytes);
    }

    /// <summary>Registers the handler of a request method, replacing an earlier one.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="handler">
    /// Receives the <c>params</c> member and returns the result. It throws <see cref="JsonRpcException"/> to answer with
    /// that error; any other exception is answered with <c>-32603</c> and the exception message.
    /// </param>
    public void OnRequest(string method, Func<JsonNode?, CancellationToken, Task<JsonNode?>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        OnRequest(method, context => handler(context.Params, context.CancellationToken));
    }

    /// <summary>Registers the handler of a request method that needs the request id, replacing an earlier one.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="handler">Receives the request and returns the result.</param>
    public void OnRequest(string method, Func<JsonRpcRequestContext, Task<JsonNode?>> handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        ArgumentNullException.ThrowIfNull(handler);
        _requestHandlers[method] = handler;
    }

    /// <summary>Registers the handler of a notification method, replacing an earlier one.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="handler">Receives the <c>params</c> member. An exception it throws is dropped: a notification has no reply.</param>
    public void OnNotification(string method, Func<JsonNode?, CancellationToken, Task> handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        ArgumentNullException.ThrowIfNull(handler);
        _notificationHandlers[method] = handler;
    }

    /// <summary>Sends a request and waits for its response. <see cref="RunAsync"/> must be running to receive it.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="parameters">The <c>params</c> member: an object or an array, or <see langword="null"/> to omit it.</param>
    /// <param name="cancellationToken">Stops the wait. Nothing is sent to the peer; see the class remarks.</param>
    /// <returns>The <c>result</c> member.</returns>
    /// <exception cref="JsonRpcException">The peer answered with an error.</exception>
    /// <exception cref="EndOfStreamException">The connection ended before the response arrived.</exception>
    public async Task<JsonNode?> SendRequestAsync(
        string method,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        try
        {
            if (_closed)
                throw new EndOfStreamException("The JSON-RPC connection has ended.");
            var message = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
            };
            if (parameters is not null)
                message["params"] = Detached(parameters);
            await WriteAsync(message, cancellationToken).ConfigureAwait(false);
            using (cancellationToken.UnsafeRegister(_ => completion.TrySetCanceled(cancellationToken), null))
                return await completion.Task.ConfigureAwait(false);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Sends a notification.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="parameters">The <c>params</c> member: an object or an array, or <see langword="null"/> to omit it.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that completes when the message is flushed.</returns>
    public Task SendNotificationAsync(string method, JsonNode? parameters = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (parameters is not null)
            message["params"] = Detached(parameters);
        return WriteAsync(message, cancellationToken);
    }

    /// <summary>Cancels the token of an incoming request that is still running.</summary>
    /// <param name="id">The request id, a string or a number, as the peer sent it.</param>
    /// <param name="suppressResponse">
    /// <see langword="true"/> sends no response for the request (the Model Context Protocol);
    /// <see langword="false"/> answers it with <c>-32800</c> once its handler stops (the Language Server Protocol).
    /// </param>
    /// <returns><see langword="false"/> when no running request has that id.</returns>
    public bool CancelIncomingRequest(JsonNode? id, bool suppressResponse = true)
    {
        var key = IdKey(id);
        if (key is null || !_incoming.TryGetValue(key, out var request))
            return false;
        request.SuppressResponse = suppressResponse;
        request.CancelRequested = true;
        try
        {
            request.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return false; // The handler finished first.
        }
        return true;
    }

    /// <summary>
    /// Reads and dispatches messages until the input ends. At the end of input it waits for the running request handlers,
    /// so their responses are still written, and then returns. It can run once.
    /// </summary>
    /// <param name="cancellationToken">Stops the connection: running handlers are cancelled and get no response.</param>
    /// <returns>A task that completes when the input has ended and every handler has finished.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="InvalidDataException">The header framing is malformed.</exception>
    /// <exception cref="IOException">Writing to the output failed.</exception>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The JSON-RPC connection has already run.");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = new List<Task>();
        try
        {
            while (true)
            {
                var status = await _reader.ReadAsync(stop.Token).ConfigureAwait(false);
                if (status == JsonRpcMessageReader.Status.End)
                    break;
                if (status == JsonRpcMessageReader.Status.TooLarge)
                {
                    await WriteGuardedAsync(Error(null, JsonRpcErrorCodes.InvalidRequest, "Message too large"), stop.Token)
                        .ConfigureAwait(false);
                    continue;
                }

                var task = await DispatchAsync(_reader.Payload, stop).ConfigureAwait(false);
                if (task is not null)
                {
                    if (running.Count >= 64)
                        running.RemoveAll(static candidate => candidate.IsCompleted);
                    running.Add(task);
                }
            }
        }
        catch
        {
            await stop.CancelAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            await Task.WhenAll(running).ConfigureAwait(false);
            _closed = true;
            foreach (var pending in _pending.Values)
                pending.TrySetException(new EndOfStreamException("The JSON-RPC connection has ended."));
        }

        if (Volatile.Read(ref _writeFailure) is { } failure)
            throw new IOException("Writing a JSON-RPC message failed.", failure);
    }

    /// <summary>Releases the writer lock. The streams stay open.</summary>
    public void Dispose() => _writeLock.Dispose();

    /// <summary>Handles one message. Returns the task of a request handler that was started, or null.</summary>
    private async Task<Task?> DispatchAsync(ReadOnlyMemory<byte> payload, CancellationTokenSource stop)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(payload.Span, documentOptions: DocumentOptions);
        }
        catch (JsonException)
        {
            await WriteGuardedAsync(Error(null, JsonRpcErrorCodes.ParseError, "Parse error"), stop.Token).ConfigureAwait(false);
            return null;
        }

        if (node is not JsonObject message)
        {
            var reason = node is JsonArray ? "Batch requests are not supported" : "Invalid Request";
            await WriteGuardedAsync(Error(null, JsonRpcErrorCodes.InvalidRequest, reason), stop.Token).ConfigureAwait(false);
            return null;
        }

        var hasId = message.TryGetPropertyValue("id", out var id);
        var validId = IdKey(id) is not null;
        var method =
            message["method"] is JsonValue methodValue && methodValue.GetValueKind() == JsonValueKind.String
                ? methodValue.GetValue<string>()
                : null;
        var versionOk =
            message["jsonrpc"] is JsonValue version
            && version.GetValueKind() == JsonValueKind.String
            && version.GetValue<string>() == "2.0";
        message.Remove("id");

        if (method is null && (message.ContainsKey("result") || message.ContainsKey("error")))
        {
            if (versionOk && validId)
                CompletePending(id!, message);
            return null;
        }

        if (!versionOk || method is null || (hasId && !validId))
        {
            await WriteGuardedAsync(Error(validId ? id : null, JsonRpcErrorCodes.InvalidRequest, "Invalid Request"), stop.Token)
                .ConfigureAwait(false);
            return null;
        }

        var parameters = message["params"];
        message.Remove("params");

        if (!hasId)
        {
            if (_notificationHandlers.TryGetValue(method, out var notificationHandler))
            {
                try
                {
                    await notificationHandler(parameters, stop.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !stop.IsCancellationRequested)
                {
                    // A notification has no reply to carry the failure.
                }
            }
            return null;
        }

        var key = IdKey(id)!;
        var request = new IncomingRequest(CancellationTokenSource.CreateLinkedTokenSource(stop.Token));
        if (!_incoming.TryAdd(key, request))
        {
            request.Cancellation.Dispose();
            await WriteGuardedAsync(Error(id, JsonRpcErrorCodes.InvalidRequest, "Request id is already in use"), stop.Token)
                .ConfigureAwait(false);
            return null;
        }
        return Task.Run(() => HandleRequestAsync(key, request, id!, method, parameters, stop.Token), CancellationToken.None);
    }

    private async Task HandleRequestAsync(
        string key,
        IncomingRequest request,
        JsonNode id,
        string method,
        JsonNode? parameters,
        CancellationToken stopToken
    )
    {
        JsonObject? response;
        try
        {
            if (!_requestHandlers.TryGetValue(method, out var handler))
                throw new JsonRpcException(JsonRpcErrorCodes.MethodNotFound, $"Method not found: {method}");
            var result = await handler(new JsonRpcRequestContext(id, parameters, request.Cancellation.Token))
                .ConfigureAwait(false);
            response = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id.DeepClone(),
                ["result"] = result is null ? null : Detached(result),
            };
        }
        catch (JsonRpcException exception)
        {
            response = Error(id, exception.Code, exception.Message, exception.ErrorData);
        }
        catch (OperationCanceledException) when (request.Cancellation.IsCancellationRequested)
        {
            response = request.CancelRequested ? Error(id, JsonRpcErrorCodes.RequestCancelled, "Request cancelled") : null;
        }
        catch (Exception exception)
        {
            response = Error(id, JsonRpcErrorCodes.InternalError, exception.Message);
        }
        finally
        {
            _incoming.TryRemove(key, out _);
            request.Cancellation.Dispose();
        }

        if (request.CancelRequested && request.SuppressResponse)
            response = null;
        if (response is not null)
            await WriteGuardedAsync(response, stopToken).ConfigureAwait(false);
    }

    private void CompletePending(JsonNode id, JsonObject message)
    {
        if (id.GetValueKind() != JsonValueKind.Number || !id.AsValue().TryGetValue<long>(out var number))
            return;
        if (!_pending.TryGetValue(number, out var completion))
            return;

        if (message["error"] is JsonObject error)
        {
            var code =
                error["code"] is JsonValue codeValue && codeValue.TryGetValue<int>(out var parsed)
                    ? parsed
                    : JsonRpcErrorCodes.InternalError;
            var text =
                error["message"] is JsonValue textValue && textValue.GetValueKind() == JsonValueKind.String
                    ? textValue.GetValue<string>()
                    : "Unknown error";
            var data = error["data"];
            error.Remove("data");
            completion.TrySetException(new JsonRpcException(code, text, data));
            return;
        }

        var result = message["result"];
        message.Remove("result");
        completion.TrySetResult(result);
    }

    /// <summary>Writes a reply; a failed or cancelled write is recorded for <see cref="RunAsync"/> instead of thrown.</summary>
    private async Task WriteGuardedAsync(JsonObject message, CancellationToken cancellationToken)
    {
        try
        {
            await WriteAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or NotSupportedException)
        {
            Interlocked.CompareExchange(ref _writeFailure, exception, null);
        }
    }

    private async Task WriteAsync(JsonObject message, CancellationToken cancellationToken)
    {
        var body = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(body, WriterOptions))
            message.WriteTo(writer);

        byte[] frame;
        if (_framing == JsonRpcFraming.ContentLength)
        {
            var header = Encoding.ASCII.GetBytes(
                string.Create(CultureInfo.InvariantCulture, $"Content-Length: {body.WrittenCount}\r\n\r\n")
            );
            frame = new byte[header.Length + body.WrittenCount];
            header.CopyTo(frame, 0);
            body.WrittenSpan.CopyTo(frame.AsSpan(header.Length));
        }
        else
        {
            frame = new byte[body.WrittenCount + 1];
            body.WrittenSpan.CopyTo(frame);
            frame[^1] = (byte)'\n';
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static JsonObject Error(JsonNode? id, int code, string message, JsonNode? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null)
            error["data"] = Detached(data);
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = error,
        };
    }

    private static JsonNode Detached(JsonNode node) => node.Parent is null ? node : node.DeepClone();

    /// <summary>The dictionary key of a request id, or null when the id is neither a string nor a number.</summary>
    private static string? IdKey(JsonNode? id) =>
        id?.GetValueKind() switch
        {
            JsonValueKind.String => "s" + id.GetValue<string>(),
            JsonValueKind.Number => "n" + id.ToJsonString(),
            _ => null,
        };

    private sealed class IncomingRequest(CancellationTokenSource cancellation)
    {
        public CancellationTokenSource Cancellation { get; } = cancellation;

        public volatile bool CancelRequested;

        public volatile bool SuppressResponse;
    }
}
