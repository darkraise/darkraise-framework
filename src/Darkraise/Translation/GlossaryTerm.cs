namespace Darkraise.Translation;

/// <summary>A term with a fixed translation.</summary>
/// <param name="Source">The term in the source language.</param>
/// <param name="Target">Its translation.</param>
public sealed record GlossaryTerm(string Source, string Target)
{
    /// <summary>
    /// The part that all inflected forms share, by which the term is found in a text, whatever its case; null for
    /// <see cref="Source"/> itself.
    /// </summary>
    public string? Stem { get; init; }
}
