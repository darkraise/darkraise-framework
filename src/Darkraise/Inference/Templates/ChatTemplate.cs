using System.Text;
using System.Text.Json;
using Darkraise.Imaging;

namespace Darkraise.Inference.Templates;

/// <summary>One message of a conversation.</summary>
/// <param name="Role">A word of the engine, such as <c>user</c>, never one of the caller: a template builds tokens with it.</param>
/// <param name="Content">The text, which can say anything.</param>
internal sealed record TemplateMessage(string Role, string Content)
{
    /// <summary>What the model thought before this answer of its own.</summary>
    internal string Reasoning { get; init; } = "";

    /// <summary>The tools that this answer calls.</summary>
    internal IReadOnlyList<TemplateCall> Calls { get; init; } = [];

    /// <summary>The call that this message has the result of; null for every other message.</summary>
    internal TemplateCall? Answered { get; init; }
}

/// <summary>A call of a tool, which the caller names.</summary>
/// <param name="Id">What links it to its result.</param>
/// <param name="Name">The tool.</param>
/// <param name="Arguments">A JSON object.</param>
internal sealed record TemplateCall(string Id, string Name, JsonElement Arguments);

/// <summary>A tool that the model can call.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Description">What it does.</param>
/// <param name="Parameters">The JSON Schema of its arguments.</param>
internal sealed record TemplateTool(string Name, string Description, JsonElement Parameters);

/// <summary>What a template makes a prompt of.</summary>
internal sealed record TemplateInput(IReadOnlyList<TemplateMessage> Messages)
{
    internal IReadOnlyList<TemplateTool> Tools { get; init; } = [];

    /// <summary>The special tokens under their names, such as <c>bos_token</c>.</summary>
    internal IReadOnlyDictionary<string, string> SpecialTokens { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether the model thinks first; null leaves it to the template.</summary>
    internal bool? Thinking { get; init; }

    /// <summary>Whether the prompt ends with what lets the model begin its answer.</summary>
    internal bool BeginsAnswer { get; init; } = true;

    internal TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}

/// <summary>A conversation as the text that the model continues, or the reason why there is none.</summary>
internal sealed record TemplatePrompt
{
    internal string Text { get; init; } = "";

    /// <summary>
    /// What the template wrote itself, in order. Only there is the text of a special token one; everywhere else it is text that
    /// came in a message.
    /// </summary>
    internal IReadOnlyList<Range> Trusted { get; init; } = [];

    /// <summary>The places in the text where something that came in a message begins, in rising order.</summary>
    internal IEnumerable<int> MessageStarts
    {
        get
        {
            int end = 0;
            foreach (Range trusted in Trusted)
            {
                if (trusted.Start.Value > end)
                    yield return end;
                end = trusted.End.Value;
            }

            if (end < Text.Length)
                yield return end;
        }
    }

    /// <summary>The template's own words when it refuses the messages, else what went wrong; null when nothing did.</summary>
    internal string? Error { get; init; }

    /// <summary>Whether the prompt ends with the mark that opens the reasoning, so that the answer begins inside of it.</summary>
    internal bool StartsInReasoning
    {
        get
        {
            ReadOnlySpan<char> text = Text.AsSpan().TrimEnd();
            return text.EndsWith(ChatTemplate.ReasoningStart)
                && Trusted is [.., Range last]
                && last.Start.Value <= text.Length - ChatTemplate.ReasoningStart.Length
                && last.End.Value >= text.Length;
        }
    }
}

/// <summary>
/// The rule by which a model wants a conversation written, in the part of the language Jinja that published models use. It is
/// read once and can then make prompts on several threads.
/// </summary>
internal sealed class ChatTemplate
{
    /// <summary>What the supported families write before they think.</summary>
    internal const string ReasoningStart = "<think>";

    private const string ThinkingSwitch = "enable_thinking";
    private const string Reasoning = "reasoning_content";
    private const int LongestError = 1000;

    private readonly ParsedTemplate _template;

    private ChatTemplate(string source, ParsedTemplate template) => (Source, _template) = (source, template);

    internal string Source { get; }

    /// <summary>Whether the template writes the tools that it gets.</summary>
    internal bool ReadsTools => _template.Names.Contains("tools");

    /// <summary>Whether the template asks if the model is to think.</summary>
    internal bool HasThinkingSwitch => _template.Names.Contains(ThinkingSwitch);

    /// <exception cref="FileFormatException">
    /// The template is broken or over the limit, or uses something that is not supported; the message names it and its line.
    /// </exception>
    internal static ChatTemplate Parse(string template, InferenceLimits limits, CancellationToken cancellationToken)
    {
        long bytes = Encoding.UTF8.GetByteCount(template);
        return bytes <= limits.MaxTemplateBytes
            ? new ChatTemplate(template, TemplateParser.Parse(template, cancellationToken))
            : throw new InferenceLimitExceededException(
                $"The chat template has {bytes} bytes, and {limits.MaxTemplateBytes} are allowed."
            );
    }

    /// <summary>Writes a conversation, as a rule up to the place where the model answers.</summary>
    internal TemplatePrompt Render(TemplateInput input, CancellationToken cancellationToken)
    {
        TemplateScope variables = new(parent: null);
        foreach ((string name, string token) in input.SpecialTokens)
            variables.Set(name, MarkedText.FromTemplate(token));
        variables.Set("messages", new ListValue([.. input.Messages.Select(ToValue)]));
        variables.Set("add_generation_prompt", input.BeginsAnswer);
        // Templates are written for transformers, which always gives these two.
        variables.Set("tools", input.Tools.Count == 0 ? null : new ListValue([.. input.Tools.Select(ToValue)]));
        variables.Set("documents", null);
        if (input.Thinking is { } thinking)
            variables.Set(ThinkingSwitch, thinking);

        TemplateRun run = new(new TemplateContext(new TemplateBudget(cancellationToken), input.TimeProvider));
        try
        {
            MarkedText text = run.Render(_template.Body, variables);
            return new TemplatePrompt { Text = text.Text, Trusted = text.FindTrusted() };
        }
        catch (TemplateFailure failure)
        {
            string error = failure.IsRefusal
                ? failure.Message
                : $"The chat template of the model fails in line {run.Line}: {failure.Message}.";
            return new TemplatePrompt { Error = error.Length > LongestError ? error[..LongestError] + "…" : error };
        }
    }

    /// <summary>A tool as the templates know it.</summary>
    internal static object ToValue(TemplateTool tool) =>
        Function(
            ("name", MarkedText.FromMessage(tool.Name)),
            ("description", MarkedText.FromMessage(tool.Description)),
            ("parameters", TemplateValues.FromJson(tool.Parameters))
        );

    private MapValue ToValue(TemplateMessage message)
    {
        MapValue value = Map(
            ("role", MarkedText.FromTemplate(message.Role)),
            ("content", MarkedText.FromMessage(message.Content))
        );
        // Without it a template looks for the marks of a reasoning in the content, where they can be text.
        if (message.Role == "assistant" && Source.Contains(Reasoning, StringComparison.Ordinal))
            value.Set(MarkedText.FromTemplate(Reasoning), MarkedText.FromMessage(message.Reasoning));
        if (message.Calls.Count > 0)
            value.Set(MarkedText.FromTemplate("tool_calls"), new ListValue([.. message.Calls.Select(ToValue)]));
        if (message.Answered is { } call)
        {
            value.Set(MarkedText.FromTemplate("name"), MarkedText.FromMessage(call.Name));
            value.Set(MarkedText.FromTemplate("tool_call_id"), MarkedText.FromMessage(call.Id));
        }

        return value;
    }

    private static object ToValue(TemplateCall call)
    {
        MapValue value = Function(
            ("name", MarkedText.FromMessage(call.Name)),
            ("arguments", TemplateValues.FromJson(call.Arguments))
        );
        value.Set(MarkedText.FromTemplate("id"), MarkedText.FromMessage(call.Id));
        return value;
    }

    private static MapValue Function(params ReadOnlySpan<(string, object?)> members) =>
        Map(("type", MarkedText.FromTemplate("function")), ("function", Map(members)));

    private static MapValue Map(params ReadOnlySpan<(string Name, object? Value)> members)
    {
        MapValue map = new();
        foreach ((string name, object? value) in members)
            map.Set(MarkedText.FromTemplate(name), value);
        return map;
    }
}
