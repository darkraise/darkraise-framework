using System.Text.RegularExpressions;
using Darkraise.Inference.Translation;

namespace Darkraise.Games.SpaceRanger.Translation;

/// <summary>The parts of game text that a translation must keep.</summary>
public static partial class SpaceRangerText
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    private const string FormatTag = "<(?i:br|clr|clrEnd|color=[^<>]*|/color)>";

    // Names are ASCII, so that a phrase of the game's language in angle brackets is still translated.
    private const string AnyTag = @"</?[A-Za-z0-9_\s]*(=[^<>]*)?>";

    // The limit on the pieces of a formula bounds the work for a text full of brackets that never close; without one, the time grows
    // with the square of their number.
    private const string QuestFormula = @"\[d[0-9]+:(?>[^\[\]]+|(?<open>\[)|(?<-open>\])){0,512}(?(open)(?!))\]";

    private const string QuestForm = @"\[[pd][0-9]+\]|" + QuestFormula + @"|\{[^{}]*\}";

    /// <summary>
    /// Finds values, which may change their place in a sentence: <c>&lt;Player&gt;</c>, <c>&lt;0&gt;</c>, <c>&lt;&gt;</c> and every
    /// other tag that is no <see cref="FormatTags"/>, and <c>[p1]</c>, <c>[d1]</c>, <c>[d1:formula]</c> and <c>{formula}</c> of quests.
    /// </summary>
    [GeneratedRegex("(?!" + FormatTag + ")" + AnyTag + "|" + QuestForm, Options)]
    public static partial Regex Placeholders { get; }

    /// <summary>
    /// Finds the tags of the text's form, which keep their order: line breaks and colours, whatever their case. One can stand inside a
    /// formula of <see cref="Placeholders"/>, whose match then holds it.
    /// </summary>
    [GeneratedRegex(FormatTag, Options)]
    public static partial Regex FormatTags { get; }

    /// <summary>Finds what either of the two finds.</summary>
    [GeneratedRegex(AnyTag + "|" + QuestForm, Options)]
    public static partial Regex ProtectedText { get; }

    /// <summary>Makes a translator keep the tags and values of the game's text: <see cref="FormatTags"/> and <see cref="Placeholders"/>.</summary>
    /// <param name="options">The options of the translator.</param>
    public static void Configure(MarianTranslatorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.FormatTags = FormatTags;
        options.Placeholders = Placeholders;
    }
}
