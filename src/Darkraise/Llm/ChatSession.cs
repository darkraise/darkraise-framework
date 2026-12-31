using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Llm;

/// <summary>A conversation that remembers its messages and runs the tools the model calls. One turn at a time.</summary>
/// <remarks>
/// Messages are only added, never changed, because providers refuse reasoning whose earlier messages differ. A turn that fails or is
/// cancelled leaves the conversation as it was, so it can be sent again; tools that had run then run again.
/// </remarks>
public sealed class ChatSession
{
    // The longest wait that a timer takes.
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly IChatClient _client;
    private readonly ChatOptions _options;
    private readonly ChatOptions _followUpOptions;
    private readonly Dictionary<string, ChatTool> _tools = new(StringComparer.Ordinal);
    private readonly int _maxToolRounds;
    private readonly int _maxToolCalls;
    private readonly TimeSpan _toolTimeout;
    private readonly TimeProvider _clock;
    private int _isRunning;

    /// <summary>Begins a conversation. The session does not dispose the client.</summary>
    /// <param name="client">The client.</param>
    /// <param name="options">The settings; null for the defaults.</param>
    /// <exception cref="ArgumentException">A limit is negative, the timeout is not positive, or two tools share a name.</exception>
    public ChatSession(IChatClient client, ChatSessionOptions? options = null)
        : this(client, options, TimeProvider.System) { }

    internal ChatSession(IChatClient client, ChatSessionOptions? options, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(client);
        options ??= new ChatSessionOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxToolRounds);
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxToolCalls);
        if (options.ToolTimeout != Timeout.InfiniteTimeSpan)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.ToolTimeout, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(options.ToolTimeout, MaxTimeout);
        }

        _client = client;
        _clock = clock;
        _maxToolRounds = options.MaxToolRounds;
        _maxToolCalls = options.MaxToolCalls;
        _toolTimeout = options.ToolTimeout;
        _options = Copy(options.Chat);
        // A model that has to call a tool in every round would never come to its answer.
        var isForced = _options.ToolChoice is { } choice && (choice == ChatToolChoice.Required || choice.ToolName is not null);
        _followUpOptions = isForced ? _options with { ToolChoice = null } : _options;
        foreach (var tool in _options.Tools)
        {
            if (!_tools.TryAdd(tool.Name, tool))
                throw new ArgumentException($"Two tools are named '{tool.Name}'.", nameof(options));
        }
        Messages = [.. options.History];
    }

    /// <summary>The conversation so far.</summary>
    public IReadOnlyList<ChatMessage> Messages { get; private set; }

    /// <summary>What all requests of the conversation used, failed turns included.</summary>
    public TokenUsage Usage { get; private set; } = new();

    /// <summary>Sends a text, runs the tools the model calls and gets the final answer.</summary>
    /// <exception cref="InvalidOperationException">Another turn is running.</exception>
    public Task<ChatResponse> SendAsync(string text, CancellationToken cancellationToken = default) =>
        SendAsync(MessageOf(text), cancellationToken);

    /// <summary>Sends a message, runs the tools the model calls and gets the final answer.</summary>
    /// <exception cref="InvalidOperationException">Another turn is running.</exception>
    public Task<ChatResponse> SendAsync(ChatMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return ChatUpdates.ReadResponseAsync(RunTurnAsync(message, isStreamed: false, cancellationToken), cancellationToken);
    }

    /// <summary>Sends a text and gets the answer piece by piece, with the tool calls and their results.</summary>
    /// <exception cref="InvalidOperationException">Another turn is running.</exception>
    public IAsyncEnumerable<ChatUpdate> StreamAsync(string text, CancellationToken cancellationToken = default) =>
        StreamAsync(MessageOf(text), cancellationToken);

    /// <summary>Sends a message and gets the answer piece by piece. The one response at the end is the final answer.</summary>
    /// <exception cref="InvalidOperationException">Another turn is running.</exception>
    public IAsyncEnumerable<ChatUpdate> StreamAsync(ChatMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return RunTurnAsync(message, isStreamed: true, cancellationToken);
    }

    private static ChatMessage MessageOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return ChatMessage.User(text);
    }

    private static ChatOptions Copy(ChatOptions options) =>
        options with
        {
            Tools = [.. options.Tools],
            StopSequences = [.. options.StopSequences],
            ExtraBody = (JsonObject?)options.ExtraBody?.DeepClone(),
            OutputFormat = options.OutputFormat is { } format
                ? format with
                {
                    Schema = (JsonObject)format.Schema.DeepClone(),
                }
                : null,
        };

    private async IAsyncEnumerable<ChatUpdate> RunTurnAsync(
        ChatMessage message,
        bool isStreamed,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        if (Interlocked.Exchange(ref _isRunning, 1) == 1)
            throw new InvalidOperationException("Another turn of this conversation is running.");
        try
        {
            List<ChatMessage> turn = [.. Messages, message];
            TokenUsage? used = null;
            var rounds = 0;
            var calls = 0;
            while (true)
            {
                var request = new ChatRequest { Messages = [.. turn], Options = rounds == 0 ? _options : _followUpOptions };
                ChatResponse? response = null;
                if (isStreamed)
                {
                    await foreach (var update in _client.StreamAsync(request, cancellationToken).ConfigureAwait(false))
                    {
                        if (update.Response is not null)
                            response = update.Response;
                        else
                            yield return update;
                    }
                    if (response is null)
                        throw new InvalidOperationException("The stream of the chat client ended without a response.");
                }
                else
                {
                    // Not made from the stream: a client may send a request again as long as nobody has seen a piece of the answer.
                    response = await _client.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
                }

                used = TokenUsage.Sum(used, response.Usage);
                if (response.Usage is not null)
                    Usage += response.Usage;

                var wanted = response.ToolCalls;
                if (!response.IsSuccessful || (wanted.Count == 0 && !response.HasOpenToolCall))
                {
                    if (response.IsSuccessful)
                        Messages = [.. turn, response.Message];
                    yield return new ChatUpdate { Response = new ChatResponse(response) { Usage = used } };
                    yield break;
                }
                if (ReasonNotToRun(response, rounds, calls + wanted.Count) is { } error)
                {
                    yield return new ChatUpdate
                    {
                        Response = new ChatResponse(response) { Usage = used, Error = error },
                    };
                    yield break;
                }

                var results = new List<ToolResultPart>();
                foreach (var call in wanted)
                {
                    var output = await RunToolAsync(call, cancellationToken).ConfigureAwait(false);
                    var result = new ToolResultPart(call.Id, call.Name, output);
                    results.Add(result);
                    yield return new ChatUpdate { ToolResult = result };
                }
                turn.Add(response.Message);
                turn.Add(ChatMessage.ToolResults(results));
                calls += wanted.Count;
                rounds++;
            }
        }
        finally
        {
            Volatile.Write(ref _isRunning, 0);
        }
    }

    private LlmError? ReasonNotToRun(ChatResponse response, int rounds, int calls)
    {
        var (kind, message) = response.FinishReason switch
        {
            _ when response.HasOpenToolCall || response.FinishReason == ChatFinishReason.Length => (
                LlmErrorKind.Truncated,
                "The answer was cut off, so its tool calls are not complete."
            ),
            not ChatFinishReason.ToolCalls => (
                LlmErrorKind.InvalidResponse,
                $"The answer calls tools, but it ended with '{response.RawFinishReason ?? response.FinishReason.ToString()}'."
            ),
            _ when rounds >= _maxToolRounds => (
                LlmErrorKind.ToolLimit,
                $"The model still calls tools after {_maxToolRounds} rounds, the most that one turn may have."
            ),
            _ when calls > _maxToolCalls => (
                LlmErrorKind.ToolLimit,
                $"The model has called {calls} tools; one turn may run {_maxToolCalls}."
            ),
            _ => default((LlmErrorKind, string?)),
        };
        return message is null ? null : new LlmError(kind, message) { RequestId = response.RequestId };
    }

    private async Task<ToolOutput> RunToolAsync(ToolCallPart call, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_tools.TryGetValue(call.Name, out var tool))
            return ToolOutput.FromError($"There is no tool named '{call.Name}'.");

        JsonElement arguments;
        try
        {
            // Some models write nothing for a tool without arguments.
            arguments = JsonText.Parse(string.IsNullOrWhiteSpace(call.Arguments) ? "{}" : call.Arguments);
        }
        catch (JsonException exception)
        {
            return ToolOutput.FromError($"The arguments are no JSON: {exception.Message}");
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = stop.Token;
        // On a thread of the pool, so that a handler that blocks its thread does not hold up the timeout.
        var running = Task.Run(() => tool.Handler(arguments, token), CancellationToken.None);
        try
        {
            return await running.WaitAsync(_toolTimeout, _clock, cancellationToken).ConfigureAwait(false)
                ?? ToolOutput.FromError("The tool returned no result.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Abandon(running);
            throw;
        }
        catch (TimeoutException) when (!running.IsCompleted)
        {
            Abandon(running);
            await stop.CancelAsync().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return ToolOutput.FromError($"The tool did not finish within {_toolTimeout}.");
        }
        catch (Exception exception)
        {
            return ToolOutput.FromError(exception.Message);
        }
    }

    // Nobody waits for the handler any more, so a late exception of it is looked at here.
    private static void Abandon(Task running) =>
        _ = running.ContinueWith(
            static ended => _ = ended.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
}
