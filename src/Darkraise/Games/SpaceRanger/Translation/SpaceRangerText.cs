using System.Text.RegularExpressions;
using Darkraise.Inference.Translation;

namespace Darkraise.Games.SpaceRanger.Translation;

/// <summary>The parts of game text that a translation must keep.</summary>
public static partial class SpaceRangerText
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    private const string FormatTag = @"<(?i:br|clr|clrEnd|fix|/[a-z]+|[a-z][a-z0-9_\s]*=[^<>]*)>";

    // Names are ASCII, so that a phrase of the game's language in angle brackets is still translated.
    private const string AnyTag = @"</?[A-Za-z0-9_\s]*(=[^<>]*)?>";

    // The limit on the pieces of a formula bounds the work for a text full of brackets that never close; without one, the time grows
    // with the square of their number. Brackets without others in them are no piece of their own, so a formula can have any number of
    // parameters.
    private const string QuestFormula =
        @"\[d[0-9]+:(?>(?>[^\[\]]+|\[[^\[\]]*\])+|(?<open>\[)|(?<-open>\])){0,512}(?(open)(?!))\]";

    private const string Formula = @"\{[^{}]*\}";

    private const string QuestForm = @"\[[a-z]+[0-9]+\]|\[[0-9]+\.\.[0-9]+\]|" + QuestFormula + "|" + Formula;

    /// <summary>
    /// Finds values, which may change their place in a sentence: <c>&lt;Player&gt;</c>, <c>&lt;0&gt;</c>, <c>&lt;&gt;</c> and every
    /// other tag that is no <see cref="FormatTags"/>, and <c>[p1]</c>, <c>[d1]</c>, <c>[1..5]</c>, <c>[d1:formula]</c> and <c>{formula}</c> of quests.
    /// </summary>
    [GeneratedRegex("(?!" + FormatTag + ")" + AnyTag + "|" + QuestForm, Options)]
    public static partial Regex Placeholders { get; }

    /// <summary>
    /// Finds the tags of the text's form, which keep their order: line breaks, colours, every other tag that has a value or ends something, whatever their case. One can stand inside a
    /// formula of <see cref="Placeholders"/>, whose match then holds it.
    /// </summary>
    [GeneratedRegex(FormatTag, Options)]
    public static partial Regex FormatTags { get; }

    /// <summary>Finds the formulas in braces, which are also <see cref="Placeholders"/>.</summary>
    [GeneratedRegex(Formula, Options)]
    public static partial Regex Formulas { get; }

    /// <summary>Finds what any of the others finds.</summary>
    [GeneratedRegex(AnyTag + "|" + QuestForm, Options)]
    public static partial Regex ProtectedText { get; }

    /// <summary>Makes a translator keep the tags and values of the game's text: <see cref="FormatTags"/>, <see cref="Placeholders"/> and <see cref="Formulas"/>.</summary>
    /// <param name="options">The options of the translator.</param>
    public static void Configure(MarianTranslatorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.FormatTags = FormatTags;
        options.Placeholders = Placeholders;
        options.Formulas = Formulas;
    }
}
