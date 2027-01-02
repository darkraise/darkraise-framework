using System.Runtime.CompilerServices;
using System.Text.Json;
using Darkraise.Net.Http;

namespace Darkraise.Llm.Http;

/// <summary>The one path of a chat call: checks the request, has it written and sent, and reads the answer.</summary>
/// <param name="codec">The JSON of the provider.</param>
/// <param name="transport">What sends the request. It is not disposed here.</param>
/// <param name="model">The model of a request that names none; may be empty.</param>
internal sealed class ChatPipeline(IChatCodec codec, LlmTransport transport, string model)
{
    // What follows the end mark is a small event that the server sends at once. Some servers then leave the connection open.
    private static readonly TimeSpan TimeAfterEnd = TimeSpan.FromSeconds(5);

    /// <summary>Gets the whole answer; see <see cref="IChatClient.CompleteAsync"/>.</summary>
    internal Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken) =>
        ChatUpdates.ReadResponseAsync(RunAsync(request, showsPieces: false, cancellationToken), cancellationToken);

    /// <summary>Gets the answer piece by piece; see <see cref="IChatClient.StreamAsync"/>.</summary>
    internal IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken) =>
        RunAsync(request, showsPieces: true, cancellationToken);

    // Once the caller has seen a piece, the request is not sent again.
    private async IAsyncEnumerable<ChatUpdate> RunAsync(
        ChatRequest request,
        bool showsPieces,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var chosen = ChatRequests.Validate(request, model);
        var budget = transport.BeginCall(chosen);
        cancellationToken.ThrowIfCancellationRequested();
        var started = transport.GetTimestamp();

        var streams = codec.CanStream(request);
        var call = codec.Write(request, chosen, streams);
        if (call.Error is { } unsupported)
        {
            transport.LogFailure(chosen, unsupported, started);
            yield return new ChatUpdate { Response = Compose(null, unsupported, call, null, null) };
            yield break;
        }

        var body = JsonBody.Write(call.Body!, request.Options?.ExtraBody);
        var accept =
            !streams ? "application/json"
            : codec.StreamFormat == ChatStreamFormat.JsonLines ? "application/x-ndjson"
            : "text/event-stream";
        while (true)
        {
            var (opened, failure) = await transport
                .OpenAsync(HttpMethod.Post, call.Path, body, accept, budget, cancellationToken)
                .ConfigureAwait(false);
            if (failure is not null)
            {
                transport.LogFailure(chosen, failure, started);
                yield return new ChatUpdate { Response = Compose(null, failure, call, opened, null) };
                yield break;
            }

            var answer = opened!;
            var outcome = new Outcome();
            await using (answer.ConfigureAwait(false))
            {
                var updates =
                    streams && !LlmTransport.IsJson(answer) && !LlmTransport.IsHtml(answer)
                        ? ReadStreamAsync(answer, call, outcome, cancellationToken)
                        : ReadWholeAsync(answer, call, outcome, cancellationToken);
                await foreach (var update in updates.ConfigureAwait(false))
                    yield return update;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var response = outcome.Response!;
            if (response.Error is not { } error)
            {
                transport.LogAnswer(chosen, answer, started, response.Usage);
            }
            else
            {
                if (
                    !(showsPieces && outcome.HasEvents)
                    && await transport.WaitToRepeatAsync(budget, error, true, null, cancellationToken).ConfigureAwait(false)
                )
                    continue;
                transport.LogFailure(chosen, error, started);
            }
            yield return new ChatUpdate { Response = response };
            yield break;
        }
    }

    private async IAsyncEnumerable<ChatUpdate> ReadStreamAsync(
        RestStreamResponse answer,
        WriteResult call,
        Outcome outcome,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var assembler = codec.CreateAssembler();
        var updates = new List<ChatUpdate>();
        LlmError? error = null;
        using var limit = transport.CreateLimit();
        using var stop = transport.Link(cancellationToken, limit.Token);
        var pieces = ChatStreamReader
            .ReadAsync(transport.Cap(answer), codec.StreamFormat, transport.MaxLineBytes, stop.Token)
            .GetAsyncEnumerator(stop.Token);
        try
        {
            var isAtEnd = false;
            while (error is null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                updates.Clear();
                try
                {
                    if (!await pieces.MoveNextAsync().ConfigureAwait(false))
                        break;
                    outcome.HasEvents = true;
                    assembler.Add(pieces.Current, updates);
                    error = assembler.Error;
                }
                catch (Exception exception) when (transport.IsFailure(exception))
                {
                    error = transport.ToError(exception, cancellationToken);
                }
                foreach (var update in updates)
                    yield return update;

                if (isAtEnd || !assembler.IsComplete)
                    continue;
                if (!codec.SendsAfterEnd)
                    break;
                isAtEnd = true;
                limit.CancelAfter(TimeAfterEnd);
            }
        }
        finally
        {
            await pieces.DisposeAsync().ConfigureAwait(false);
        }

        if (assembler.IsComplete && error is { Kind: LlmErrorKind.Interrupted or LlmErrorKind.Timeout })
            error = null;
        if (!assembler.IsComplete)
            error ??= new LlmError(LlmErrorKind.Interrupted, "The answer broke off before its end.");
        outcome.Response = Finish(assembler, error, call, answer);
    }

    private async IAsyncEnumerable<ChatUpdate> ReadWholeAsync(
        RestStreamResponse answer,
        WriteResult call,
        Outcome outcome,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var read = await transport.ReadJsonAsync(answer, cancellationToken).ConfigureAwait(false);
        outcome.Response = read.IsSuccessful
            ? Compose(codec.Read(read.Value), null, call, answer, read.Value)
            : Compose(null, read.Error, call, answer, null);
        if (!outcome.Response.IsSuccessful)
            yield break;

        outcome.HasEvents = true;
        foreach (var part in outcome.Response.Message.Parts)
        {
            if (UpdateOf(part) is { } update)
                yield return update;
        }
    }

    private static ChatUpdate? UpdateOf(ChatPart part) =>
        part switch
        {
            TextPart { Text.Length: > 0 } text => new ChatUpdate { Text = text.Text },
            ReasoningPart { Text.Length: > 0 } reasoning => new ChatUpdate { Reasoning = reasoning.Text },
            ToolCallPart call => new ChatUpdate { ToolCall = call },
            _ => null,
        };

    private ChatResponse Finish(IStreamAssembler assembler, LlmError? error, WriteResult call, RestStreamResponse answer)
    {
        try
        {
            var whole = assembler.Finish();
            return whole.ValueKind == JsonValueKind.Undefined
                ? Compose(null, error, call, answer, null)
                : Compose(codec.Read(whole), error, call, answer, whole, assembler.HasOpenToolCall);
        }
        catch (JsonException exception)
        {
            return Compose(null, error ?? transport.ToError(exception, CancellationToken.None), call, answer, null);
        }
    }

    // An error of the call wins over what the codec makes of the part that arrived.
    private ChatResponse Compose(
        ChatResponse? read,
        LlmError? callError,
        WriteResult call,
        RestStreamResponse? answer,
        JsonElement? raw,
        bool hasOpenToolCall = false
    )
    {
        var error = callError ?? read?.Error;
        if (error is null && read?.Message is null)
            error = new LlmError(LlmErrorKind.InvalidResponse, "The answer holds no message.");
        if (error is not null)
        {
            error = transport.Errors.Redact(error);
            if (answer is not null)
                error = transport.WithHeadersOf(answer, error);
        }

        return new ChatResponse
        {
            Message = read?.Message,
            // Some providers refuse with an error and give no answer whose end would say so.
            FinishReason =
                callError?.Kind == LlmErrorKind.Refused ? ChatFinishReason.Refusal
                : callError is null ? read?.FinishReason ?? ChatFinishReason.None
                : ChatFinishReason.None,
            RawFinishReason = read?.RawFinishReason,
            Usage = read?.Usage,
            Model = read?.Model,
            RequestId = (answer is null ? null : transport.RequestIdOf(answer)) ?? error?.RequestId ?? read?.RequestId,
            Error = error,
            Warnings = [.. call.Warnings, .. read?.Warnings ?? []],
            Headers = HeadersOf(answer),
            Raw = raw,
            HasOpenToolCall = hasOpenToolCall,
        };
    }

    private static Dictionary<string, string> HeadersOf(RestStreamResponse? answer)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (answer is null)
            return headers;
        foreach (var (name, values) in answer.Headers)
        {
            if (!name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                headers[name] = string.Join(", ", values);
        }
        return headers;
    }

    private sealed class Outcome
    {
        public bool HasEvents { get; set; }

        public ChatResponse? Response { get; set; }
    }
}
