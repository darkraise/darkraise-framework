namespace Darkraise.Llm;

/// <summary>Checks a request for what is wrong whatever the provider.</summary>
internal static class ChatRequests
{
    /// <summary>Checks a request and gives the model to use.</summary>
    /// <param name="request">The request.</param>
    /// <param name="clientModel">The model of a request that names none; may be empty.</param>
    /// <returns>The model of the request, else that of the client.</returns>
    /// <exception cref="ArgumentException">The request is wrong in itself.</exception>
    internal static string Validate(ChatRequest request, string clientModel)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMessages(request);
        if (request.Options is not null)
            ValidateOptions(request, request.Options);

        var model = request.Options?.Model;
        if (string.IsNullOrWhiteSpace(model))
            model = clientModel;
        if (string.IsNullOrWhiteSpace(model))
            throw new ArgumentException("Neither the request nor the client names a model.", nameof(request));
        return model;
    }

    /// <summary>Whether a text can be the name of a tool or the id of a call at every provider: <c>^[a-zA-Z0-9_-]{1,64}$</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True when it can.</returns>
    internal static bool IsIdentifier(string text) =>
        text.Length is > 0 and <= 64 && text.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private static void ValidateMessages(ChatRequest request)
    {
        var messages = request.Messages;
        if (messages.Count == 0)
            throw new ArgumentException("The request has no message.", nameof(request));
        if (messages[^1].Role == ChatRole.Assistant)
            throw new ArgumentException(
                "The last message is the model's. It has to be the user's or hold tool results.",
                nameof(request)
            );

        string[] openCalls = [];
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            string[] calls = [.. message.Parts.OfType<ToolCallPart>().Select(call => call.Id)];
            string[] results = [.. message.Parts.OfType<ToolResultPart>().Select(result => result.CallId)];

            if (calls.Length > 0 && message.Role != ChatRole.Assistant)
                throw new ArgumentException($"Message {i} holds a tool call, but it is not the model's.", nameof(request));
            if (message.Role == ChatRole.Tool)
            {
                if (openCalls.Length == 0)
                    throw new ArgumentException(
                        $"Message {i} holds tool results, but the message before it calls no tool.",
                        nameof(request)
                    );
                if (results.Length != message.Parts.Count || !results.SequenceEqual(openCalls, StringComparer.Ordinal))
                    throw new ArgumentException(
                        $"Message {i} has to hold one result for each tool call of the message before it, in the order of the "
                            + "calls, and nothing else.",
                        nameof(request)
                    );
            }
            else if (openCalls.Length > 0)
            {
                throw new ArgumentException(
                    $"Message {i - 1} calls tools, but the message after it does not hold their results.",
                    nameof(request)
                );
            }
            else if (results.Length > 0)
            {
                throw new ArgumentException($"Message {i} holds a tool result, but it is no tool message.", nameof(request));
            }
            openCalls = calls;
        }
    }

    private static void ValidateOptions(ChatRequest request, ChatOptions options)
    {
        if (options.MaxOutputTokens < 1)
            throw new ArgumentException($"{nameof(ChatOptions.MaxOutputTokens)} is below 1.", nameof(request));

        ReadOnlySpan<(string Name, double? Value)> numbers =
        [
            (nameof(ChatOptions.Temperature), options.Temperature),
            (nameof(ChatOptions.TopP), options.TopP),
            (nameof(ChatOptions.MinP), options.MinP),
            (nameof(ChatOptions.RepetitionPenalty), options.RepetitionPenalty),
        ];
        foreach (var (name, value) in numbers)
        {
            if (value is { } number && !double.IsFinite(number))
                throw new ArgumentException($"{name} is not a finite number.", nameof(request));
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in options.Tools)
        {
            if (!names.Add(tool.Name))
                throw new ArgumentException($"Two tools are named '{tool.Name}'.", nameof(request));
        }
        if (options.ToolChoice?.ToolName is { } chosen && !names.Contains(chosen))
            throw new ArgumentException(
                $"The tool choice names '{chosen}', which is not among the tools of the request.",
                nameof(request)
            );
    }
}
