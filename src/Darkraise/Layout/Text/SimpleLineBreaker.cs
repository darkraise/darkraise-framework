namespace Darkraise.Layout.Text;

/// <summary>
/// A small line breaker for left-to-right text, not UAX #14: breaks after spaces and tabs, after hyphens, slashes,
/// dashes, zero-width spaces and soft hyphens, around atomic inlines (U+FFFC) and ideographs, and forced breaks after
/// newlines. No break comes before a no-break space or a closing mark, after an opening one, or inside an emoji
/// sequence (a zero-width joiner, a variation selector, a skin tone).
/// </summary>
public sealed class SimpleLineBreaker : ILineBreaker
{
    /// <summary>The shared instance; it holds no state.</summary>
    public static SimpleLineBreaker Instance { get; } = new();

    /// <inheritdoc/>
    public void FindBreaks(ReadOnlySpan<char> text, Span<LineBreakKind> breaks)
    {
        if (breaks.Length < text.Length)
            throw new ArgumentException("The span is shorter than the text.", nameof(breaks));
        for (int i = 0; i < text.Length; i++)
            breaks[i] = Kind(text, i);
    }

    private static LineBreakKind Kind(ReadOnlySpan<char> text, int i)
    {
        char c = text[i];
        if (c is '\n' or '\u2028' or '\u2029' || (c == '\r' && (i + 1 == text.Length || text[i + 1] != '\n')))
            return LineBreakKind.Mandatory;
        if (i + 1 == text.Length || char.IsHighSurrogate(c))
            return LineBreakKind.None;
        char next = text[i + 1];
        if (IsGlue(next) || IsGlue(c) || IsSpace(next) || next is '\n' or '\r' or '\u2028' or '\u2029')
            return LineBreakKind.None;
        if (IsSpace(c) || c is '\u200B' or '\u00AD' or '\uFFFC' or '\u2013' or '\u2014' || next is '\uFFFC' or '\u2014')
            return LineBreakKind.Allowed;
        if (IsClosing(next) || IsOpening(c) || c == '\u200D' || ExtendsEmoji(CodePointAt(text, i + 1)))
            return LineBreakKind.None;
        // A hyphen or slash between word characters, not before a digit ("-5", "1/2").
        if (c is '-' or '\u2010' or '/' && i > 0 && !IsSpace(text[i - 1]) && !char.IsAsciiDigit(next))
            return LineBreakKind.Allowed;
        int baseEnd = c == '\uFE0F' && i > 0 ? i - 1 : i;
        if (IsIdeographic(CodePointBefore(text, baseEnd)) || IsIdeographic(CodePointAt(text, i + 1)))
            return LineBreakKind.Allowed;
        return LineBreakKind.None;
    }

    private static bool IsSpace(char c) =>
        c is ' ' or '\t' or '\u3000' or '\u1680' or (>= '\u2000' and <= '\u2006') or '\u2008' or '\u2009' or '\u200A' or '\u205F';

    // No break on either side: no-break spaces, the word joiner and the zero-width no-break space.
    private static bool IsGlue(char c) => c is '\u00A0' or '\u202F' or '\u2007' or '\u2060' or '\uFEFF' or '\u2011';

    // Joined to the character before it: the zero-width joiner, the emoji variation selector and the skin tones.
    private static bool ExtendsEmoji(int c) => c is 0x200D or 0xFE0F or (>= 0x1F3FB and <= 0x1F3FF);

    private static bool IsClosing(char c) =>
        c
            is ')'
                or ']'
                or '}'
                or ','
                or '.'
                or ':'
                or ';'
                or '!'
                or '?'
                or '\u2026'
                or '\u3001'
                or '\u3002'
                or '\uFF0C'
                or '\uFF0E'
                or '\uFF09'
                or '\uFF01'
                or '\uFF1F'
                or '\uFF1A'
                or '\uFF1B'
                or '\u300D'
                or '\u300F'
                or '\u3011'
                or '\u3009'
                or '\u300B';

    private static bool IsOpening(char c) =>
        c is '(' or '[' or '{' or '\uFF08' or '\u300C' or '\u300E' or '\u3010' or '\u3008' or '\u300A' or '\u201C' or '\u2018';

    private static int CodePointAt(ReadOnlySpan<char> text, int i) =>
        char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
            ? char.ConvertToUtf32(text[i], text[i + 1])
            : text[i];

    private static int CodePointBefore(ReadOnlySpan<char> text, int end) =>
        char.IsLowSurrogate(text[end]) && end > 0 && char.IsHighSurrogate(text[end - 1])
            ? char.ConvertToUtf32(text[end - 1], text[end])
            : text[end];

    // CJK ideographs and punctuation, kana, Hangul syllables, full-width forms and emoji: breaks may come between any
    // two of them.
    internal static bool IsIdeographic(int c) =>
        c
            is (>= 0x2E80 and <= 0x2FFF)
                or (>= 0x3001 and <= 0x30FF)
                or (>= 0x3400 and <= 0x4DBF)
                or (>= 0x4E00 and <= 0x9FFF)
                or (>= 0xAC00 and <= 0xD7AF)
                or (>= 0xF900 and <= 0xFAFF)
                or (>= 0xFF00 and <= 0xFF60)
                or (>= 0x20000 and <= 0x3FFFF)
                or (>= 0x1F300 and <= 0x1FAFF);
}
