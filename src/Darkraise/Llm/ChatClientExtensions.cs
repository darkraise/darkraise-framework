using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Llm.Schemas;

namespace Darkraise.Llm;

/// <summary>The short forms of a chat call.</summary>
public static class ChatClientExtensions
{
    /// <summary>Gets the answer to one text.</summary>
    public static Task<ChatResponse> CompleteAsync(
        this IChatClient client,
        string prompt,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.CompleteAsync(RequestOf(prompt, options), cancellationToken);
    }

    /// <summary>Gets the answer to one text piece by piece.</summary>
    public static IAsyncEnumerable<ChatUpdate> StreamAsync(
        this IChatClient client,
        string prompt,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.StreamAsync(RequestOf(prompt, options), cancellationToken);
    }

    /// <summary>Gets the answer to one text as a <typeparamref name="T"/>.</summary>
    /// <exception cref="ArgumentException">
    /// The type has no schema that providers take: it is recursive or holds a dictionary. Or the options hold tools or an output
    /// format of their own.
    /// </exception>
    public static Task<ChatResponse<T>> CompleteAsync<T>(
        this IChatClient client,
        string prompt,
        JsonTypeInfo<T> resultType,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default
    ) => client.CompleteAsync(RequestOf(prompt, options), resultType, cancellationToken);

    /// <summary>
    /// Gets the answer as a <typeparamref name="T"/>. The model is given the type's JSON Schema and the answer is checked against it. One
    /// that does not fit is asked for once more, and after that is an <see cref="LlmErrorKind.InvalidOutput"/>.
    /// </summary>
    /// <param name="client">The client.</param>
    /// <param name="request">The request, without tools and without an output format of its own.</param>
    /// <param name="resultType">The type's metadata from a source-generated <c>JsonSerializerContext</c>.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <exception cref="ArgumentException">
    /// The type has no schema that providers take: it is recursive or holds a dictionary. Or the request holds tools or an output
    /// format of its own.
    /// </exception>
    public static async Task<ChatResponse<T>> CompleteAsync<T>(
        this IChatClient client,
        ChatRequest request,
        JsonTypeInfo<T> resultType,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(resultType);
        var options = request.Options ?? new ChatOptions();
        if (options.Tools.Count > 0)
            throw new ArgumentException("A typed answer takes no tools; a ChatSession runs them.", nameof(request));
        if (options.OutputFormat is not null)
            throw new ArgumentException("The output format of a typed answer comes from its type.", nameof(request));

        var format = new ChatOutputFormat(NameOf(resultType.Type), JsonSchemas.For(resultType));
        var typed = new ChatRequest { Messages = request.Messages, Options = options with { OutputFormat = format } };
        var first = await client.CompleteAsync(typed, cancellationToken).ConfigureAwait(false);
        var answer = Read(first, resultType, usedBefore: null, out var problem);
        if (answer.Error?.Kind != LlmErrorKind.InvalidOutput)
            return answer;

        // Calls that nobody answers would make the longer conversation a wrong request.
        if (problem is not null && first is { Message: { } wrong, ToolCalls.Count: 0 })
        {
            var correction =
                $"That is not the JSON that was asked for: {problem.TrimEnd('.')}. Answer again with the whole JSON value alone.";
            typed = new ChatRequest
            {
                Messages = [.. request.Messages, wrong, ChatMessage.User(correction)],
                Options = typed.Options,
            };
        }
        var second = await client.CompleteAsync(typed, cancellationToken).ConfigureAwait(false);
        return Read(second, resultType, first.Usage, out _);
    }

    private static ChatRequest RequestOf(string prompt, ChatOptions? options)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        return new ChatRequest { Messages = [ChatMessage.User(prompt)], Options = options };
    }

    // The problem is one that the model can correct; an answer without any text has none.
    private static ChatResponse<T> Read<T>(
        ChatResponse response,
        JsonTypeInfo<T> resultType,
        TokenUsage? usedBefore,
        out string? problem
    )
    {
        problem = null;
        T? value = default;
        var error = response.Error;
        if (response.IsSuccessful)
        {
            if (response.FinishReason == ChatFinishReason.Length)
            {
                error = Error(LlmErrorKind.Truncated, "The answer was cut off, so its JSON is not complete.");
            }
            else if (string.IsNullOrWhiteSpace(response.Text))
            {
                error = Error(LlmErrorKind.InvalidOutput, "The answer is empty, although JSON was asked for.");
            }
            else
            {
                problem = ReadValue(response.Text, resultType, out value);
                if (problem is not null)
                    error = Error(LlmErrorKind.InvalidOutput, $"The answer is not the JSON that was asked for: {problem}");
            }
        }
        return new ChatResponse<T>(response)
        {
            Value = value,
            Error = error,
            Usage = TokenUsage.Sum(usedBefore, response.Usage),
        };

        LlmError Error(LlmErrorKind kind, string message) => new(kind, message) { RequestId = response.RequestId };
    }

    private static string? ReadValue<T>(string text, JsonTypeInfo<T> resultType, out T? value)
    {
        JsonElement json;
        try
        {
            json = JsonText.Parse(WithoutFence(text));
        }
        catch (JsonException exception)
        {
            value = default;
            return exception.Message;
        }
        return JsonSchemas.Read(json, resultType, out value);
    }

    private static string WithoutFence(string text)
    {
        const string Fence = "```";
        text = text.Trim();
        if (
            text.Length < 2 * Fence.Length
            || !text.StartsWith(Fence, StringComparison.Ordinal)
            || !text.EndsWith(Fence, StringComparison.Ordinal)
        )
            return text;
        var body = text.AsSpan(Fence.Length, text.Length - 2 * Fence.Length);
        while (!body.IsEmpty && char.IsAsciiLetter(body[0]))
            body = body[1..];
        return body.ToString();
    }

    private static string NameOf(Type type)
    {
        var name = string.Concat(type.Name.Where(char.IsAsciiLetterOrDigit).Take(64));
        return name.Length > 0 ? name : "result";
    }
}
