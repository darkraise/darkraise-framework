using System.Collections.Frozen;
using System.Globalization;

namespace Darkraise.Inference.Tokenization;

/// <summary>
/// Finds the sentences of a Russian or English text. In doubt it leaves two sentences together, because half a sentence
/// translates worse than two.
/// </summary>
internal static class SentenceSplitter
{
    // What a marker begins with.
    private const char MarkerStart = '⦃';
    private const string Ends = ".!?…";
    private const string Closing = "»”“\"'’)]";
    private const string Opening = "«“„\"'‘([";
    private const string Dashes = "-–—―−";

    // Single letters, such as initials and "т. е.", need no entry.
    private static readonly FrozenSet<string> Abbreviations = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        [
            // Russian
            "акад",
            "англ",
            "буд",
            "вв",
            "вкл",
            "гг",
            "гл",
            "гр",
            "греч",
            "доб",
            "доп",
            "досл",
            "доц",
            "др",
            "ед",
            "зав",
            "зам",
            "изд",
            "илл",
            "им",
            "инж",
            "испр",
            "итал",
            "кап",
            "кв",
            "кол",
            "комн",
            "коп",
            "корп",
            "лат",
            "лейт",
            "макс",
            "мин",
            "млн",
            "млрд",
            "напр",
            "нач",
            "нем",
            "обл",
            "обр",
            "оз",
            "отд",
            "пер",
            "пл",
            "пом",
            "пос",
            "пп",
            "пр",
            "прим",
            "проф",
            "просп",
            "разд",
            "ред",
            "рис",
            "рр",
            "руб",
            "русск",
            "св",
            "сб",
            "сек",
            "сер",
            "см",
            "соч",
            "спец",
            "ср",
            "ст",
            "стр",
            "табл",
            "тел",
            "тж",
            "тов",
            "тыс",
            "ул",
            "устар",
            "фр",
            "франц",
            "чел",
            "экз",
            "эт",
            "юж",
            "яз",
            // English
            "adm",
            "al",
            "approx",
            "apr",
            "aug",
            "ave",
            "blvd",
            "capt",
            "cf",
            "cmdr",
            "co",
            "col",
            "corp",
            "dec",
            "dept",
            "dr",
            "ed",
            "eds",
            "esq",
            "est",
            "etc",
            "feb",
            "fig",
            "figs",
            "ft",
            "gen",
            "gov",
            "hon",
            "inc",
            "jan",
            "jr",
            "lt",
            "ltd",
            "maj",
            "messrs",
            "mr",
            "mrs",
            "ms",
            "mt",
            "nov",
            "oct",
            "pp",
            "prof",
            "rev",
            "sen",
            "sept",
            "sgt",
            "sr",
            "st",
            "vol",
            "vs",
        ]
    );

    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> AbbreviationsBySpan =
        Abbreviations.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>The places of the sentences in their order, without the white space around them.</summary>
    internal static List<Range> Split(ReadOnlySpan<char> text)
    {
        List<Range> sentences = [];
        int start = SkipSpaces(text, 0);
        for (int i = start; i < text.Length; )
        {
            if (!Ends.Contains(text[i]))
            {
                i++;
                continue;
            }

            int sign = i;
            while (i < text.Length && Ends.Contains(text[i]))
                i++;
            bool isFullStop = i == sign + 1 && text[sign] == '.';
            while (i < text.Length && Closing.Contains(text[i]))
                i++;
            int next = SkipSpaces(text, i);
            if (
                next == i
                || next == text.Length
                || !CanBegin(text[next])
                || isFullStop && IsShortened(text[start..sign], text[next])
            )
                continue;
            sentences.Add(start..i);
            i = start = next;
        }

        int end = text.Length;
        while (end > start && char.IsWhiteSpace(text[end - 1]))
            end--;
        if (end > start)
            sentences.Add(start..end);
        return sentences;
    }

    private static int SkipSpaces(ReadOnlySpan<char> text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;
        return index;
    }

    private static bool CanBegin(char c) =>
        char.IsUpper(c) || char.IsDigit(c) || c == MarkerStart || Opening.Contains(c) || Dashes.Contains(c);

    /// <summary>Whether a full stop after the text belongs to its last word: an abbreviation, an initial or a number.</summary>
    private static bool IsShortened(ReadOnlySpan<char> text, char next)
    {
        int start = text.Length;
        int letters = 0;
        int digits = 0;
        for (; start > 0; start--)
        {
            char c = text[start - 1];
            if (char.IsLetter(c))
                letters++;
            else if (char.IsDigit(c))
                digits++;
            else if (c is not ('-' or '\'' or '’') && char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                break;
        }

        ReadOnlySpan<char> word = text[start..];
        return letters == 0 && digits > 0
            || letters == 1 && digits == 0
            || AbbreviationsBySpan.Contains(word)
            // Before anything but a number it is a word.
            || char.IsDigit(next) && word.Equals("no", StringComparison.OrdinalIgnoreCase);
    }
}
