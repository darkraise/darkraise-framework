using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Darkraise.Net.JsonRpc;

/// <summary>
/// A JSON-RPC 2.0 peer over a pair of byte streams. It answers the requests and notifications the other side sends
/// through registered handlers, and sends requests and notifications of its own.
/// </summary>
/// <remarks>
/// <para>
/// Incoming messages are taken in arrival order. Requests then run concurrently, each on the thread pool. A notification
/// holds back every message that came after it until its handler has ended, so its handler should be short. The answers to
/// this side's own requests are held back too: when <see cref="SendRequestAsync"/> returns, the notifications that came
/// before the answer, such as partial results, have been handled. The one exception is the end of the input: an answer waits
/// for them five seconds longer at the most.
/// </para>
/// <para>
/// A notification handler may await a request that it sends itself: the answer to it is not held back while the handler
/// runs. The notifications that came before that answer are then handled after the handler has ended, so a caller who
/// wants partial results sends the request from work that the handler does not await. A notification handler must not wait
/// for the answer to a request that it did not send itself, neither directly nor through other work, because that answer
/// may stand behind it, and it has to end by itself: while the other side stays, only a token that the caller cancels
/// ends such a wait. It must not wait for its own request either where the other side, before it answers, asks this side
/// something or waits for a notification to be handled: that message stands behind the handler too. Reading goes on
/// meanwhile, and the messages behind the handler, and the error replies that a stuck output holds up, wait in memory
/// without a bound.
/// </para>
/// <para>
/// Every message is written whole, one after the other, and flushed, as UTF-8 without a byte order mark. When a write
/// fails or is cut, the other side may have read a part of the message, so nothing is written after it: that send and every
/// later one fail with an <see cref="IOException"/> around the first failure.
/// </para>
/// <para>
/// Batches are not supported: an array is answered with one <c>-32600</c> error whose id is null. The Model Context
/// Protocol removed batching in its 2025-06-18 revision and the Language Server Protocol never used it.
/// </para>
/// <para>
/// Cancellation is a protocol matter left to the caller: cancelling <see cref="SendRequestAsync"/> stops the wait and
/// tells the other side nothing, and a notification handler for <c>$/cancelRequest</c> or <c>notifications/cancelled</c>
/// calls <see cref="CancelIncomingRequest"/>.
/// </para>
/// <para>The connection does not own its streams: disposing it leaves them open.</para>
/// </remarks>
public sealed class JsonRpcConnection : IDisposable
{
    /// <summary>The default bound on the bytes of one incoming message: 64 MiB.</summary>
    public const int DefaultMaxMessageBytes = 64 * 1024 * 1024;

    /// <summary>How long the answers that wait in the queue keep their place once the input has ended.</summary>
    private static readonly TimeSpan AnswersKeepTheirPlace = TimeSpan.FromSeconds(5);

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Stream _output;
    private readonly JsonRpcFraming _framing;
    private readonly JsonRpcMessageReader _reader;
    private readonly TimeProvider _timeProvider;

    // Neither is disposed: a write that Dispose has cut may still have to give its turn on, and without a wait handle or a
    // timer they hold nothing to release.
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _writing = new();
    private readonly ConcurrentDictionary<string, Func<JsonRpcRequestContext, Task<JsonNode?>>> _requestHandlers = new(
        StringComparer.Ordinal
    );
    private readonly ConcurrentDictionary<string, Func<JsonNode?, CancellationToken, Task>> _notificationHandlers = new(
        StringComparer.Ordinal
    );
    private readonly ConcurrentDictionary<long, PendingRequest> _pending = new();
    private readonly ConcurrentDictionary<string, IncomingRequest> _incoming = new(StringComparer.Ordinal);

    // The notification handler of this connection that the current code belongs to. Each connection has its own, so a
    // handler of another connection is none here.
    private readonly AsyncLocal<NotificationScope?> _notification = new();
    private Exception? _writeFailure;
    private long _nextId;
    private int _started;
    private int _disposed;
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
        : this(input, output, framing, maxMessageBytes, TimeProvider.System) { }

    /// <summary>Creates a connection on a clock of the caller's.</summary>
    internal JsonRpcConnection(
        Stream input,
        Stream output,
        JsonRpcFraming framing,
        int maxMessageBytes,
        TimeProvider timeProvider
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);
        _output = output;
        _framing = framing;
        _timeProvider = timeProvider;
        _reader = new JsonRpcMessageReader(input, framing, maxMessageBytes);
    }

    /// <summary>Registers the handler of a request method, replacing an earlier one.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="handler">
    /// Receives the <c>params</c> member and returns the result. It throws <see cref="JsonRpcException"/> to answer with
    /// that error; any other exception is answered with <c>-32603</c> and the exception message, and so is a result that
    /// cannot be written as JSON.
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
    /// <param name="handler">
    /// Receives the <c>params</c> member. Every later message waits until it has ended. It may wait for the answer to a
    /// request that it sends itself, unless the other side asks something back before it answers, but not for the answer to
    /// another one; see the class remarks. An exception it throws is dropped: a notification has no reply.
    /// </param>
    public void OnNotification(string method, Func<JsonNode?, CancellationToken, Task> handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        ArgumentNullException.ThrowIfNull(handler);
        _notificationHandlers[method] = handler;
    }

    /// <summary>Sends a request and waits for its response. <see cref="RunAsync"/> must be running to receive it.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="parameters">The <c>params</c> member: an object or an array, or <see langword="null"/> to omit it.</param>
    /// <param name="cancellationToken">
    /// Stops the wait. A request whose turn to be written has not come is not sent; one whose turn has come is written
    /// whole all the same. The other side is not told; see the class remarks. Give one when the other side cannot be
    /// trusted to answer: a response that cannot be read names no request, so its request waits on.
    /// </param>
    /// <returns>
    /// The <c>result</c> member, once the notifications that came before the answer have been handled, or five seconds after
    /// the end of the input at the latest. Inside a notification handler the answer comes at once, and those notifications are handled after the handler has ended. Such
    /// a handler must not wait for a request that other code sent, nor for one that the other side answers only after it has
    /// asked something back; see the class remarks.
    /// </returns>
    /// <exception cref="JsonRpcException">The peer answered with an error.</exception>
    /// <exception cref="EndOfStreamException">
    /// The connection ended before the response arrived, or was cancelled or failed before it was delivered.
    /// </exception>
    /// <exception cref="IOException">Writing to the output failed, for this message or an earlier one.</exception>
    /// <exception cref="ObjectDisposedException">The connection was disposed before the response was delivered.</exception>
    public async Task<JsonNode?> SendRequestAsync(
        string method,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var id = Interlocked.Increment(ref _nextId);
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null)
            message["params"] = Detached(parameters);
        var frame = Frame(message);

        // Everything that can end the request settles this completion, and only it is awaited: the answer, the end of the
        // connection, the caller's token and a failed write.
        var pending = new PendingRequest(_notification.Value);
        var completion = pending.Completion;
        _pending[id] = pending;
        try
        {
            using (cancellationToken.UnsafeRegister(_ => completion.TrySetCanceled(cancellationToken), null))
            {
                // Looked at after the request is pending: Dispose and Close either find it there or are seen here.
                if (Volatile.Read(ref _disposed) != 0)
                    completion.TrySetException(Disposed());
                else if (_closed)
                    completion.TrySetException(Ended());
                else
                    _ = WriteRequestAsync(frame, completion, cancellationToken);
                return await completion.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Sends a notification.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="parameters">The <c>params</c> member: an object or an array, or <see langword="null"/> to omit it.</param>
    /// <param name="cancellationToken">
    /// Stops the wait. A notification whose turn to be written has not come is not sent; one whose turn has come is
    /// written whole all the same.
    /// </param>
    /// <returns>A task that completes when the message is flushed.</returns>
    /// <exception cref="IOException">
    /// Writing to the output failed, for this message or an earlier one, or <see cref="RunAsync"/> was cancelled or failed.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The connection was disposed before the message was written.</exception>
    public Task SendNotificationAsync(string method, JsonNode? parameters = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (parameters is not null)
            message["params"] = Detached(parameters);
        return WriteAsync(message, cancellationToken);
    }

    /// <summary>
    /// Cancels the token of an incoming request that is still running. It returns at once: what is registered on the token
    /// runs on the thread pool, and what that throws is dropped.
    /// </summary>
    /// <param name="id">The request id, a string or a number, as the peer sent it.</param>
    /// <param name="suppressResponse">
    /// <see langword="true"/> sends no response for the request (the Model Context Protocol);
    /// <see langword="false"/> answers it with <c>-32800</c> once its handler stops (the Language Server Protocol).
    /// </param>
    /// <returns><see langword="false"/> when no running request has that id.</returns>
    public bool CancelIncomingRequest(JsonNode? id, bool suppressResponse = true)
    {
        var key = JsonRpcMessage.KeyOf(id);
        if (key is null || !_incoming.TryGetValue(key, out var request))
            return false;
        request.SuppressResponse = suppressResponse;
        request.CancelRequested = true;
        try
        {
            // The caller is mostly a notification handler, and every later message waits for that one.
            _ = ObserveAsync(request.Cancellation.CancelAsync());
        }
        catch (ObjectDisposedException)
        {
            return false; // The handler finished first.
        }
        return true;

        static async Task ObserveAsync(Task cancelling) =>
            await cancelling.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>
    /// Reads and dispatches messages until the input ends. Then every request of this side whose response has not been read
    /// fails, the messages that were read are handled, the running handlers are waited for, their responses are written, and
    /// the method returns. It can run once.
    /// </summary>
    /// <remarks>
    /// Responses that were read before the input ended are still delivered in their place, but five seconds after the end
    /// at the latest. The method waits until the replies are written: when the other side has closed its end of the input
    /// and neither reads nor closes the output, only <paramref name="cancellationToken"/> or <see cref="Dispose"/> ends the
    /// run.
    /// </remarks>
    /// <param name="cancellationToken">
    /// Stops the connection: running handlers are cancelled and get no response, messages that wait are dropped, and a
    /// message that is being written is cut.
    /// </param>
    /// <returns>A task that completes when the input has ended and every handler has finished.</returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled, before the input ended or after it.
    /// </exception>
    /// <exception cref="InvalidDataException">The header framing is malformed.</exception>
    /// <exception cref="IOException">Writing to the output failed.</exception>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The JSON-RPC connection has already run.");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.Token.UnsafeRegister(static state => ((JsonRpcConnection)state!).Abort(), this);

        // Without a bound: a reader that waits for room sees neither the answer that would make it nor the end of the input.
        var waiting = Channel.CreateUnbounded<Incoming>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var dispatch = DispatchAsync(waiting.Reader, stop.Token);
        Exception? failure = null;
        try
        {
            await ReadMessagesAsync(waiting.Writer, stop.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        // First of all, because a handler that is waited for below may itself wait for an answer that cannot come.
        Close(failure is null ? static pending => !pending.IsAnswered : static _ => true);
        if (failure is not null)
            await stop.CancelAsync().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        waiting.Writer.Complete();
        await WaitForDispatchAsync(dispatch).ConfigureAwait(false);

        if (failure is null && !cancellationToken.IsCancellationRequested)
        {
            if (Volatile.Read(ref _writeFailure) is { } writeFailure)
                throw new IOException("Writing a JSON-RPC message failed.", writeFailure);
            return;
        }

        // Abort may not have run yet: a token calls back one registration after the other, the last one first, and what
        // ended the waits above may be such a callback and this its continuation.
        Close(static _ => true);
        await _writing.CancelAsync().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (failure is null or OperationCanceledException)
            cancellationToken.ThrowIfCancellationRequested();
        if (failure is not null)
            ExceptionDispatchInfo.Throw(failure);
    }

    /// <summary>
    /// Ends the sending: a message that is being written is cut, and the requests that wait for an answer and every later
    /// send fail with <see cref="ObjectDisposedException"/>. A run goes on until its input ends or its token is cancelled.
    /// The streams stay open.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        foreach (var pending in _pending.Values)
            pending.Completion.TrySetException(Disposed());
        _writing.Cancel();
    }

    /// <summary>
    /// Waits for the dispatcher. A handler may wait for an answer that stands behind it in the queue, sent by other code,
    /// and nobody else can end that wait once the other side has gone: so after a while the answers leave the queue.
    /// </summary>
    private async Task WaitForDispatchAsync(Task dispatch)
    {
        try
        {
            await dispatch.WaitAsync(AnswersKeepTheirPlace, _timeProvider).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            foreach (var pending in _pending.Values)
                pending.Deliver();
            await dispatch.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads until the input ends. It runs no handler, writes nothing and waits for no room, so none of these can keep it
    /// from an answer or from the end.
    /// </summary>
    private async Task ReadMessagesAsync(ChannelWriter<Incoming> waiting, CancellationToken stopToken)
    {
        while (true)
        {
            var status = await _reader.ReadAsync(stopToken).ConfigureAwait(false);
            if (status == JsonRpcMessageReader.Status.End)
                return;

            var message =
                status == JsonRpcMessageReader.Status.TooLarge
                    ? JsonRpcMessage.Rejected(null, JsonRpcErrorCodes.InvalidRequest, "Message too large")
                    : JsonRpcMessage.Read(_reader.Payload.Span);
            if (message.Kind == JsonRpcMessageKind.Response)
            {
                // An answer that nobody waits for, and a second one, are dropped.
                if (FindPending(message) is not { } pending || !pending.TryAnswer((JsonObject)message.Body!))
                    continue;
                if (pending.Sender is { HasEnded: false })
                    pending.Deliver(); // In the queue it would wait for the handler that waits for it.
                else
                    waiting.TryWrite(new Incoming(message, pending));
            }
            else if (message.Kind != JsonRpcMessageKind.Ignored)
            {
                waiting.TryWrite(new Incoming(message, null));
            }
        }
    }

    /// <summary>
    /// Takes the messages in arrival order until there are no more or the connection stops, and then waits for the requests
    /// and replies it has started. In between it waits for the handlers of notifications alone. It never faults.
    /// </summary>
    private async Task DispatchAsync(ChannelReader<Incoming> waiting, CancellationToken stopToken)
    {
        var running = new List<Task>();
        var tidyAt = 64;
        try
        {
            await foreach (var (message, pending) in waiting.ReadAllAsync(stopToken).ConfigureAwait(false))
            {
                // The channel hands out what it holds without looking at the token.
                if (stopToken.IsCancellationRequested)
                    break;
                if (pending is not null)
                {
                    pending.Deliver();
                    continue;
                }
                if (message.Kind == JsonRpcMessageKind.Notification)
                {
                    await NotifyAsync(message, stopToken).ConfigureAwait(false);
                    continue;
                }

                if (running.Count >= tidyAt)
                {
                    // Not at every message: with many that do not end, each would look at all of them.
                    running.RemoveAll(static candidate => candidate.IsCompleted);
                    tidyAt = Math.Max(64, running.Count * 2);
                }
                running.Add(
                    message.Kind == JsonRpcMessageKind.Rejected
                        ? ReplyInOrderAsync(Error(message.Id, message.ErrorCode, message.Reason!), stopToken)
                        : StartRequest(message, stopToken)
                );
            }
        }
        catch (OperationCanceledException) when (stopToken.IsCancellationRequested) { }

        await Task.WhenAll(running).ConfigureAwait(false);
    }

    private async Task NotifyAsync(JsonRpcMessage notification, CancellationToken stopToken)
    {
        if (!_notificationHandlers.TryGetValue(notification.Method!, out var handler))
            return;

        // Set for the handler and what it starts: the caller of an async method does not see it.
        var scope = new NotificationScope();
        _notification.Value = scope;
        try
        {
            await handler(notification.Body, stopToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A notification has no reply to carry the failure.
        }
        finally
        {
            // Work that the handler left behind is held back by later handlers like any other.
            scope.HasEnded = true;
        }
    }

    /// <summary>Starts the handler of a request, or the reply that its id is taken. The task it returns never faults.</summary>
    private Task StartRequest(JsonRpcMessage message, CancellationToken stopToken)
    {
        var id = message.Id!;
        var key = message.Key!;
        var request = new IncomingRequest(CancellationTokenSource.CreateLinkedTokenSource(stopToken));
        if (!_incoming.TryAdd(key, request))
        {
            request.Cancellation.Dispose();
            return ReplyInOrderAsync(Error(id, JsonRpcErrorCodes.InvalidRequest, "Request id is already in use"), stopToken);
        }
        return Task.Run(
            () => HandleRequestAsync(key, request, id, message.Method!, message.Body, stopToken),
            CancellationToken.None
        );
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
        byte[]? response;
        try
        {
            if (!_requestHandlers.TryGetValue(method, out var handler))
                throw new JsonRpcException(JsonRpcErrorCodes.MethodNotFound, $"Method not found: {method}");
            var result = await handler(new JsonRpcRequestContext(id, parameters, request.Cancellation.Token))
                .ConfigureAwait(false);
            response = Frame(
                new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id.DeepClone(),
                    ["result"] = result is null ? null : Detached(result),
                }
            );
        }
        catch (OperationCanceledException) when (request.Cancellation.IsCancellationRequested)
        {
            response = request.CancelRequested ? Frame(Error(id, JsonRpcErrorCodes.RequestCancelled, "Request cancelled")) : null;
        }
        catch (Exception exception)
        {
            response = FailureFrame(id, exception);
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

    /// <summary>The reply for a handler that failed, or whose result cannot be written as JSON.</summary>
    private byte[] FailureFrame(JsonNode id, Exception exception)
    {
        try
        {
            return Frame(
                exception is JsonRpcException error
                    ? Error(id, error.Code, error.Message, error.ErrorData)
                    : Error(id, JsonRpcErrorCodes.InternalError, exception.Message)
            );
        }
        catch (Exception unwritable)
        {
            // The data of the handler's error is no JSON either.
            return Frame(Error(id, JsonRpcErrorCodes.InternalError, unwritable.Message));
        }
    }

    /// <summary>The request of this side that a response answers, or null when none with its id waits.</summary>
    private PendingRequest? FindPending(JsonRpcMessage response)
    {
        var id = response.Id!;
        return
            id.GetValueKind() == JsonValueKind.Number
            && id.AsValue().TryGetValue<long>(out var number)
            && _pending.TryGetValue(number, out var pending)
            ? pending
            : null;
    }

    /// <summary>The failure an <c>error</c> member stands for. What is no error object becomes the data of one.</summary>
    private static JsonRpcException ReadError(JsonNode error)
    {
        try
        {
            if (error is JsonObject members)
            {
                var code =
                    members["code"] is JsonValue codeValue && codeValue.TryGetValue<int>(out var parsed)
                        ? parsed
                        : JsonRpcErrorCodes.InternalError;
                var text = ReadErrorText(members["message"]);
                var data = members["data"];
                members.Remove("data");
                return new JsonRpcException(code, text ?? "Unknown error", data);
            }
        }
        catch (InvalidOperationException)
        {
            // A member name holds broken UTF-8, so no member can be read.
        }
        return new JsonRpcException(JsonRpcErrorCodes.InternalError, "Unknown error", error);
    }

    private static string? ReadErrorText(JsonNode? text)
    {
        try
        {
            return text?.GetValueKind() == JsonValueKind.String ? text.GetValue<string>() : null;
        }
        catch (InvalidOperationException)
        {
            return null; // A lone surrogate or broken UTF-8.
        }
    }

    /// <summary>Fails the requests that <paramref name="lost"/> names, and every later one.</summary>
    private void Close(Func<PendingRequest, bool> lost)
    {
        _closed = true;
        foreach (var pending in _pending.Values)
        {
            if (lost(pending))
                pending.Completion.TrySetException(Ended());
        }
    }

    /// <summary>Ends the connection in both directions, the pending requests first: they fail because it ended.</summary>
    private void Abort()
    {
        Close(static _ => true);
        _writing.Cancel();
    }

    private static EndOfStreamException Ended() => new("The JSON-RPC connection has ended.");

    private static ObjectDisposedException Disposed() => new(typeof(JsonRpcConnection).FullName);

    /// <summary>
    /// Writes an error reply that no handler made. Its turn at the output is taken before this returns, so such replies keep
    /// their order, and the output is written to on the thread pool, so one that blocks does not hold the dispatcher.
    /// </summary>
    private Task ReplyInOrderAsync(JsonObject reply, CancellationToken stopToken) =>
        WriteGuardedAsync(Frame(reply), stopToken, elsewhere: true);

    /// <summary>
    /// Writes a reply. A failure is kept for <see cref="RunAsync"/> instead of thrown; once the connection stops there is
    /// nothing to keep.
    /// </summary>
    private async Task WriteGuardedAsync(byte[] frame, CancellationToken stopToken, bool elsewhere = false)
    {
        try
        {
            await WriteAsync(frame, answer: null, stopToken, elsewhere).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            if (!stopToken.IsCancellationRequested)
                Interlocked.CompareExchange(ref _writeFailure, exception, null);
        }
    }

    /// <summary>Writes a request. It never faults: a failure ends the request.</summary>
    private async Task WriteRequestAsync(
        byte[] frame,
        TaskCompletionSource<JsonNode?> completion,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await WriteAsync(frame, completion.Task, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            completion.TrySetCanceled(cancellationToken);
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
    }

    private async Task WriteAsync(JsonObject message, CancellationToken cancellationToken) =>
        await WriteAsync(Frame(message), answer: null, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Waits for the turn of a frame and then until it is written. The token withdraws a frame whose turn has not come and
    /// afterwards ends this wait alone. The end of the connection ends both waits, because a stream may not look at a token.
    /// </summary>
    /// <param name="frame">The bytes of the message with its framing.</param>
    /// <param name="answer">
    /// What a request waits for, or null for any other message. A request that is settled when its turn comes is not sent.
    /// </param>
    /// <param name="cancellationToken">The token of the caller.</param>
    /// <param name="elsewhere">Whether the output is written to on the thread pool and never on the caller's thread.</param>
    private async Task WriteAsync(byte[] frame, Task? answer, CancellationToken cancellationToken, bool elsewhere = false)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _writing.Token);
        try
        {
            await _writeLock.WaitAsync(waiting.Token).ConfigureAwait(false);
            var withdrawal = waiting.Token;
            var writing = elsewhere
                ? Task.Run(() => WriteInTurnAsync(frame, answer, withdrawal), CancellationToken.None)
                : WriteInTurnAsync(frame, answer, withdrawal);
            if (await writing.WaitAsync(waiting.Token).ConfigureAwait(false))
                return;
        }
        catch (OperationCanceledException)
        {
            // What follows says who gave up.
        }

        // The thread that is here may be inside Dispose or the Cancel of a token, which must not run the code that awaits
        // this message: that code may block, and other waits have still to be ended.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Volatile.Read(ref _writeFailure) is { } failure)
            throw new IOException("Writing a JSON-RPC message failed.", failure);
        throw new IOException("The JSON-RPC connection has ended.");
    }

    /// <summary>
    /// Writes one frame and gives the turn on. Nobody needs to wait for it: it never faults, and it holds the turn until
    /// the stream has let go of the frame. The first failure is kept, and nothing is written after it.
    /// </summary>
    /// <returns>Whether the frame went out whole, or did not have to.</returns>
    private async Task<bool> WriteInTurnAsync(byte[] frame, Task? answer, CancellationToken withdrawal)
    {
        try
        {
            if (withdrawal.IsCancellationRequested || Volatile.Read(ref _writeFailure) is not null)
                return false;
            if (answer is { IsCompleted: true })
                return true;
            await _output.WriteAsync(frame, _writing.Token).ConfigureAwait(false);
            await _output.FlushAsync(_writing.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception)
        {
            Interlocked.CompareExchange(ref _writeFailure, exception, null);
            return false;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>The bytes of a message with its framing. It throws for a value that is no JSON, before anything is sent.</summary>
    private byte[] Frame(JsonObject message)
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
        return frame;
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

    /// <summary>A message that waits for the dispatcher, with the request it answers when it is an answer.</summary>
    private readonly record struct Incoming(JsonRpcMessage Message, PendingRequest? Pending);

    /// <summary>One run of a notification handler.</summary>
    private sealed class NotificationScope
    {
        public volatile bool HasEnded;
    }

    /// <summary>A request of this side that waits for its answer.</summary>
    /// <param name="sender">The notification handler that sent it, or null.</param>
    private sealed class PendingRequest(NotificationScope? sender)
    {
        private volatile bool _isAnswered;
        private JsonObject? _answer;

        public NotificationScope? Sender { get; } = sender;

        public TaskCompletionSource<JsonNode?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Whether the answer has been read, delivered or not.</summary>
        public bool IsAnswered => _isAnswered;

        /// <summary>Keeps the answer until it is delivered. Only the reader calls this; the first answer counts.</summary>
        public bool TryAnswer(JsonObject answer)
        {
            if (_isAnswered)
                return false;
            Volatile.Write(ref _answer, answer);
            _isAnswered = true;
            return true;
        }

        /// <summary>Gives the answer to the caller, once, from whichever thread is first.</summary>
        public void Deliver()
        {
            if (Interlocked.Exchange(ref _answer, null) is not { } answer)
                return;
            if (answer["error"] is { } error)
            {
                answer.Remove("error");
                Completion.TrySetException(ReadError(error));
                return;
            }

            var result = answer["result"];
            answer.Remove("result");
            Completion.TrySetResult(result);
        }
    }

    private sealed class IncomingRequest(CancellationTokenSource cancellation)
    {
        public CancellationTokenSource Cancellation { get; } = cancellation;

        public volatile bool CancelRequested;

        public volatile bool SuppressResponse;
    }
}
