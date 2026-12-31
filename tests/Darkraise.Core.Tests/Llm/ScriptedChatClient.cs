using System.Runtime.CompilerServices;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

// A chat client without a provider that keeps the rules of IChatClient. Each request takes the next answer of the script and is
// kept in Requests; one request too many fails the test.
internal sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<Func<ChatRequest, CancellationToken, Task<ChatResponse>>> _script = new();
    private readonly List<ChatRequest> _requests = [];
    private readonly List<bool> _wereStreamed = [];

    public string Provider => "scripted";

    public string Model { get; init; } = "scripted-model";

    public IReadOnlyList<ChatRequest> Requests => _requests;

    // For each request whether it was asked for piece by piece.
    public IReadOnlyList<bool> WereStreamed => _wereStreamed;

    public bool IsDisposed { get; private set; }

    public ScriptedChatClient Answer(string text, TokenUsage? usage = null) =>
        Answer(
            new ChatResponse
            {
                Message = ChatMessage.Assistant(text),
                FinishReason = ChatFinishReason.Stop,
                Usage = usage,
            }
        );

    public ScriptedChatClient Call(params ToolCallPart[] calls) =>
        Answer(
            new ChatResponse { Message = new ChatMessage(ChatRole.Assistant, calls), FinishReason = ChatFinishReason.ToolCalls }
        );

    public ScriptedChatClient Fail(LlmErrorKind kind, string message = "The script fails here.") =>
        Answer(new ChatResponse { Error = new LlmError(kind, message) });

    public ScriptedChatClient Answer(ChatResponse response) => Answer((_, _) => Task.FromResult(response));

    // For an answer that depends on the request, or that waits: for a signal of the test or for the cancellation of the call.
    public ScriptedChatClient Answer(Func<ChatRequest, CancellationToken, Task<ChatResponse>> answer)
    {
        _script.Enqueue(answer);
        return this;
    }

    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        ChatUpdates.ReadResponseAsync(RunAsync(request, isStreamed: false, cancellationToken), cancellationToken);

    public IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        RunAsync(request, isStreamed: true, cancellationToken);

    public void Dispose() => IsDisposed = true;

    private async IAsyncEnumerable<ChatUpdate> RunAsync(
        ChatRequest request,
        bool isStreamed,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ChatRequests.Validate(request, Model);
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Add(request);
        _wereStreamed.Add(isStreamed);
        if (!_script.TryDequeue(out var answer))
            throw new InvalidOperationException($"The script has no answer for request {_requests.Count}.");

        var response = await answer(request, cancellationToken);
        foreach (var update in (response.Message?.Parts ?? []).SelectMany(Pieces))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return update;
        }
        yield return new ChatUpdate { Response = response };
    }

    private static IEnumerable<ChatUpdate> Pieces(ChatPart part) =>
        part switch
        {
            TextPart text => text.Text.Chunk(4).Select(piece => new ChatUpdate { Text = new string(piece) }),
            ReasoningPart reasoning => [new ChatUpdate { Reasoning = reasoning.Text }],
            ToolCallPart call => [new ChatUpdate { ToolCall = call }],
            _ => [],
        };
}
