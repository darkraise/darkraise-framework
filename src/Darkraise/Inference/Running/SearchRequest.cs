namespace Darkraise.Inference.Running;

/// <summary>A text that is to be translated, as tokens.</summary>
/// <param name="Source">Its tokens, the end token included.</param>
/// <param name="Limit">The most tokens of the translation, the end token included.</param>
internal sealed record SearchRequest(int[] Source, int Limit)
{
    /// <summary>Markers that the translation has to have once each, in any order.</summary>
    internal IReadOnlyList<int> Values { get; init; } = [];

    /// <summary>Markers that the translation has to have once each, in this order.</summary>
    internal IReadOnlyList<int> Tags { get; init; } = [];

    /// <summary>Whether a group of tokens may not follow itself a second time, so that it stands there twice at most.</summary>
    internal bool BansRepetition { get; init; }

    /// <summary>Drops the text, also while its batch runs.</summary>
    internal CancellationToken CancellationToken { get; init; }
}

/// <summary>A translation that a search has found.</summary>
/// <param name="Tokens">Its tokens without the end token.</param>
/// <param name="Score">The mean log-probability of a token, the end token included.</param>
/// <param name="IsComplete">Whether the end token was written; otherwise the translation was cut off at the limit.</param>
internal sealed record Hypothesis(int[] Tokens, float Score, bool IsComplete);

/// <summary>What a search has found.</summary>
/// <param name="Hypotheses">The translations, the best score first. There is at least one when nothing failed.</param>
/// <param name="Error">What failed, for the user; null when nothing did.</param>
internal sealed record SearchResult(IReadOnlyList<Hypothesis> Hypotheses, string? Error = null);
