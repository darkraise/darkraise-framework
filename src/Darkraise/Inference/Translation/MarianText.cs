namespace Darkraise.Inference.Translation;

/// <summary>A text for <see cref="MarianTranslator"/> with what only this text needs.</summary>
/// <param name="Text">The text.</param>
public sealed record MarianText(string Text)
{
    /// <summary>The kind of this text; null for that of <see cref="MarianTranslatorOptions.Category"/>.</summary>
    public string? Category { get; init; }

    /// <summary>
    /// Parts whose translation is known, such as names and terms. The model reads a value in the place of each, so it chooses the
    /// place in the sentence and not the words.
    /// </summary>
    public IReadOnlyList<KnownTranslation> Known { get; init; } = [];
}

/// <summary>A part of a text whose translation is known.</summary>
/// <param name="Start">Its first character.</param>
/// <param name="Length">Its characters, at least one.</param>
/// <param name="Translation">What the translation has for it.</param>
public sealed record KnownTranslation(int Start, int Length, string Translation);
