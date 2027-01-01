using System.Text.RegularExpressions;
using Darkraise.Translation;

namespace Darkraise.Inference.Translation;

/// <summary>How a Marian model is loaded, and how it translates.</summary>
public sealed class MarianTranslatorOptions : ModelLoadOptions
{
    /// <summary>
    /// Finds values that stay as they are and may change their place in the sentence, such as names in brackets.
    /// </summary>
    public Regex? Placeholders { get; set; }

    /// <summary>
    /// Finds tags of the text's form, which stay as they are and keep their order, such as colours and line breaks.
    /// </summary>
    public Regex? FormatTags { get; set; }

    /// <summary>
    /// Finds values that are computed, such as <c>{[p1] + 2}</c>. They are kept as those of <see cref="Placeholders"/> are, but some
    /// models were trained with markers of their own for them. What both find is a formula.
    /// </summary>
    public Regex? Formulas { get; set; }

    /// <summary>
    /// A word for the kind of text that the model was trained with, such as <c>ui</c> or <c>dialog</c>; null for none.
    /// </summary>
    public string? Category { get; set; }

    /// <summary>A text that is a term as a whole gets its translation without the model.</summary>
    public IReadOnlyList<GlossaryTerm> Glossary { get; set; } = [];

    /// <summary>
    /// The translations that are followed at the same time. One is nearly twice as fast as the default of 4.
    /// </summary>
    public int Beams { get; set; } = 4;

    /// <summary>Lets the model write all its tokens, also those that only the source language has.</summary>
    public bool UseWholeVocabulary { get; set; }
}
