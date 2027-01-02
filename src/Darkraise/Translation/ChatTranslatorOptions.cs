using System.Text.RegularExpressions;
using Darkraise.Llm;

namespace Darkraise.Translation;

/// <summary>Settings of a <see cref="ChatTranslator"/>, which reads them once, when it is made.</summary>
public sealed class ChatTranslatorOptions
{
    /// <summary>What the model should know of the text and its style, such as "Dialogue of a space game; informal".</summary>
    public string Instructions { get; set; } = "";

    /// <summary>Terms with a fixed translation. A request names only those that its text holds.</summary>
    public IReadOnlyList<GlossaryTerm> Glossary { get; set; } = [];

    /// <summary>
    /// Finds what has to stay as it is, such as tags and placeholders. A translation that lost, added or changed one is asked for once
    /// more and then fails. It also runs over what the model wrote, so a pattern whose time does not explode is needed, or one with a
    /// timeout; <c>[GeneratedRegex]</c> is the best way to make it.
    /// </summary>
    public Regex? ProtectedText { get; set; }

    /// <summary>
    /// Writes the whole prompt from the text and the terms it holds, for a model that was trained on a form of its own; null for the
    /// built-in one. <see cref="Instructions"/> are not sent then.
    /// </summary>
    public Func<TranslationInput, IReadOnlyList<GlossaryTerm>, string>? Prompt { get; set; }

    /// <summary>
    /// How the model answers: its reasoning, its sampling and the rest. The instructions belong into <see cref="Instructions"/>, and
    /// tools and an output format have no place in a translation, so those three stay unset.
    /// </summary>
    public ChatOptions Chat { get; set; } = new();
}
