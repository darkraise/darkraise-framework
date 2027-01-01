using Darkraise.Inference.Constraints;

namespace Darkraise.Inference;

/// <summary>An answer, or why there is none.</summary>
public sealed record GenerationResult
{
    /// <summary>The answer, without the reasoning.</summary>
    public string Text { get; init; } = "";

    /// <summary>What the model thought before it answered; null when it did not.</summary>
    public string? Reasoning { get; init; }

    /// <summary>Why the answer ends.</summary>
    public GenerationEnd End { get; init; }

    /// <summary>The tokens of the prompt.</summary>
    public int PromptTokens { get; init; }

    /// <summary>The tokens of the prompt that did not have to be read, because another text began with them.</summary>
    public int CachedTokens { get; init; }

    /// <summary>The tokens that the model wrote, those of the reasoning included and the one that ends the answer not.</summary>
    public int AnswerTokens { get; init; }

    /// <summary>What failed, for the user; null when nothing did. The text is then what was made before.</summary>
    public string? Error { get; init; }

    /// <summary>Whether nothing failed.</summary>
    public bool IsSuccess => Error is null;

    /// <summary>What kind of failure <see cref="Error"/> tells of.</summary>
    internal GenerationFailure Failure { get; init; }

    /// <summary>Whether the answer ends within a call of a tool, of which nothing is given then.</summary>
    internal bool HasOpenCall { get; init; }
}

/// <summary>Why an answer ends.</summary>
public enum GenerationEnd
{
    /// <summary>The model ended it, or nothing more can follow under its constraint.</summary>
    Complete,

    /// <summary>One of <see cref="GenerationOptions.StopTexts"/> came.</summary>
    StopText,

    /// <summary>It has <see cref="GenerationOptions.MaxTokens"/>.</summary>
    TokenLimit,

    /// <summary>Prompt and answer have as many tokens as the model takes.</summary>
    ContextFull,

    /// <summary><see cref="GenerationResult.Error"/> says what went wrong.</summary>
    Failed,
}

/// <summary>A part of an answer, as soon as it is there.</summary>
/// <param name="Text">The text that comes next.</param>
/// <param name="IsReasoning">Whether it belongs to the reasoning.</param>
/// <param name="Result">The whole answer in the last update, which has no text; else null.</param>
public readonly record struct GenerationUpdate(string Text, bool IsReasoning, GenerationResult? Result)
{
    /// <summary>A complete call of a tool, in an update without a text; else null.</summary>
    internal ToolCall? Call { get; init; }
}

internal enum GenerationFailure
{
    None,
    PromptTooLong,

    /// <summary>The model does not say how a conversation is written.</summary>
    NoTemplate,

    /// <summary>The chat template refuses the messages, or fails.</summary>
    Template,

    /// <summary>The device was lost, or the model gave what no token can be chosen from.</summary>
    Model,
}
