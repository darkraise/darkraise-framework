using System.Globalization;
using Darkraise.Text.Unicode;

namespace Darkraise.Layout;

// What a reader takes for one character, where no line may end: a letter with its marks, a surrogate pair, an emoji
// sequence.
internal static class Characters
{
    // Nothing below the first combining mark joins what is beside it; a CRLF pair, which does, never gets here.
    private const char FirstJoining = '\u0300';

    // Whether a text may hold a character of more than one unit.
    internal static bool MayJoin(ReadOnlySpan<char> text) => text.ContainsAnyExceptInRange('\0', (char)(FirstJoining - 1));

    // The units of the character that starts at a place in the text.
    internal static int LengthAt(ReadOnlySpan<char> text, int start) =>
        text[start] < FirstJoining && (start + 1 == text.Length || text[start + 1] < FirstJoining)
            ? 1
            : StringInfo.GetNextTextElementLength(text[start..]);

    // Whether a character is drawn in one glyph with the next one, as in a ligature: the caret offsets then put the whole
    // width on the last of them, and a line that ended before it would lose the glyph.
    internal static bool SharesGlyph(ReadOnlySpan<char> text, ReadOnlySpan<float> caretOffsets, int start, int end) =>
        caretOffsets[end] == caretOffsets[start] && IsDrawn(text[start]);

    // Whether a character shows a glyph, so that one of no width can only be part of a ligature.
    internal static bool IsDrawn(char c) => char.IsLetterOrDigit(c) || char.IsPunctuation(c) || char.IsSymbol(c);

    // Whether letter-spacing follows the character this unit ends. Chrome leaves it out behind the characters that only
    // direct or join text; a zero-width joiner or non-joiner ends the character before it, which has its spacing.
    internal static bool TakesSpacing(char c) =>
        c
            is not (
                '\u00AD'
                or '\u061C'
                or '\u180E'
                or '\u200B'
                or '\u200E'
                or '\u200F'
                or (>= '\u202A' and <= '\u202E')
                or (>= '\u2060' and <= '\u2069')
                or '\uFEFF'
            );

    // The units that take no letter-spacing because the letters of their script join, which it would pull apart; null for none.
    // Digits and signs go with the letters they are among, and a space keeps its spacing, as in Chrome. Mongolian and Phags-pa
    // are spaced here, and not there: a page from left to right stays as it was.
    internal static bool[]? KeptTogether(ReadOnlySpan<char> text)
    {
        if (!MayJoin(text))
            return null;
        bool[]? kept = null;
        foreach (ScriptRun run in ScriptRuns.Enumerate(text))
            if (
                run.Script
                is UnicodeScript.Arabic
                    or UnicodeScript.Syriac
                    or UnicodeScript.Nko
                    or UnicodeScript.Mandaic
                    or UnicodeScript.HanifiRohingya
            )
            {
                kept ??= new bool[text.Length];
                for (int i = run.Start; i < run.Start + run.Length; i++)
                    kept[i] = text[i] is not (' ' or '\u00A0' or '\t');
            }
        return kept;
    }
}
