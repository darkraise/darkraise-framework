using Darkraise.Inference.Constraints;
using Darkraise.Inference.Running;

namespace Darkraise.Inference;

/// <summary>
/// How an answer is made. What is null comes from the model's own settings, and without those is the plain choice: the
/// likeliest token, up to the end of the context.
/// </summary>
public sealed record GenerationOptions
{
    /// <summary>The most tokens that the model writes, its reasoning included.</summary>
    public int? MaxTokens { get; init; }

    /// <summary>How much chance there is. 0 always takes the likeliest token.</summary>
    public float? Temperature { get; init; }

    /// <summary>Keeps the likeliest tokens that have this share of the probability together; 1 keeps all.</summary>
    public float? TopP { get; init; }

    /// <summary>Keeps this many of the likeliest tokens; 0 keeps all.</summary>
    public int? TopK { get; init; }

    /// <summary>Keeps the tokens that are at least this part as likely as the likeliest one; 0 keeps all.</summary>
    public float? MinP { get; init; }

    /// <summary>Makes the tokens of the last 256 less likely when it is above 1, which changes nothing.</summary>
    public float? RepetitionPenalty { get; init; }

    /// <summary>
    /// Is taken from the logit of every token that the answer already has; 0 changes nothing. It does not act where a schema or a
    /// call of a tool holds the answer. Null is 0 when <see cref="Temperature"/> is given, else what the model's publisher advises.
    /// </summary>
    public float? PresencePenalty { get; init; }

    /// <summary>The same seed gives the same answer on the same processor, whatever else runs.</summary>
    public int? Seed { get; init; }

    /// <summary>Texts that end the answer and are not part of it. The reasoning may have them.</summary>
    public IReadOnlyList<string> StopTexts { get; init; } = [];

    /// <summary>
    /// Whether a model that can think first does so; null for what its template does. It changes nothing when the template has no
    /// switch for it, nor for a text that goes on without a template.
    /// </summary>
    public bool? Thinking { get; init; }

    /// <summary>What the answer must look like; null for anything.</summary>
    public OutputConstraint? Constraint { get; init; }

    /// <summary>The tools that the answer can call, which <see cref="Constraint"/> cannot stand beside; null for none.</summary>
    internal ToolRules? Tools { get; init; }
}
