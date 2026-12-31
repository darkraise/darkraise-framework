using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Inference.Templates;

/// <summary>One message of a conversation.</summary>
/// <param name="Role">A word of the engine, such as <c>user</c>, never one of the caller: a template builds tokens with it.</param>
/// <param name="Content">The text, which can say anything.</param>
internal sealed record TemplateMessage(string Role, string Content);

/// <summary>What a template makes a prompt of.</summary>
internal sealed record TemplateInput(IReadOnlyList<TemplateMessage> Messages)
{
    /// <summary>The special tokens under their names, such as <c>bos_token</c>.</summary>
    internal IReadOnlyDictionary<string, string> SpecialTokens { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether the model thinks first; null leaves it to the template.</summary>
    internal bool? Thinking { get; init; }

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
    private const int LongestError = 1000;

    private readonly ParsedTemplate _template;

    private ChatTemplate(ParsedTemplate template) => _template = template;

    /// <summary>Whether the template asks if the model is to think.</summary>
    internal bool HasThinkingSwitch => _template.Names.Contains(ThinkingSwitch);

    /// <exception cref="FileFormatException">
    /// The template is broken or over the limit, or uses something that is not supported; the message names it and its line.
    /// </exception>
    internal static ChatTemplate Parse(string template, InferenceLimits limits, CancellationToken cancellationToken)
    {
        long bytes = Encoding.UTF8.GetByteCount(template);
        return bytes <= limits.MaxTemplateBytes
            ? new ChatTemplate(TemplateParser.Parse(template, cancellationToken))
            : throw new InferenceLimitExceededException(
                $"The chat template has {bytes} bytes, and {limits.MaxTemplateBytes} are allowed."
            );
    }

    /// <summary>Writes a conversation up to the place where the model answers.</summary>
    internal TemplatePrompt Render(TemplateInput input, CancellationToken cancellationToken)
    {
        TemplateScope variables = new(parent: null);
        foreach ((string name, string token) in input.SpecialTokens)
            variables.Set(name, MarkedText.FromTemplate(token));
        variables.Set("messages", new ListValue([.. input.Messages.Select(ToValue)]));
        variables.Set("add_generation_prompt", true);
        // Templates are written for transformers, which always gives these two.
        variables.Set("tools", null);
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

    private static MapValue ToValue(TemplateMessage message)
    {
        MapValue value = new();
        value.Set(MarkedText.FromTemplate("role"), MarkedText.FromTemplate(message.Role));
        value.Set(MarkedText.FromTemplate("content"), MarkedText.FromMessage(message.Content));
        return value;
    }
}
