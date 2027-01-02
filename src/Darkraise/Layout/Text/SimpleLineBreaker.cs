using System.Buffers;

namespace Darkraise.Layout.Text;

/// <summary>
/// A small line breaker for left-to-right text, not UAX #14. It breaks after spaces, tabs, zero-width spaces, soft
/// hyphens, hyphens and dashes, around atomic inlines (U+FFFC), ideographs and emoji, and forcibly after newlines.
/// Between two ASCII characters it breaks where Chrome does: after a question mark, after a hyphen but before a digit
/// only behind a letter or digit, and never after a slash. No break comes before a no-break space or a closing mark,
/// after an opening one, between two em dashes, or inside a flag or an emoji sequence. Thai and Lao, which need a
/// dictionary, break at their spaces alone.
/// </summary>
public sealed class SimpleLineBreaker : ILineBreaker
{
    // The ASCII characters behind which a line may end before an opening bracket.
    private static readonly SearchValues<char> BeforeBracket = SearchValues.Create("!\"#%&)*+,.:;=>\\]|}~");

    // What starts no line beside a character that is not ASCII: closing punctuation, quotes, hyphens and signs like the
    // degree's, and the marks that repeat, lengthen or voice the character before them.
    private static readonly SearchValues<char> Closing = SearchValues.Create(
        "!),.:;?]}\"'%-/|\u00A2\u00B0\u00BB\u2010\u2013\u2019\u201D\u2025\u2026\u2027\u2030\u2032\u2033\u203A\u2103"
            + "\u3001\u3002\u3009\u300B\u300D\u300F\u3011\u3015\u3017\u301F\uFF01\uFF09\uFF0C\uFF0E\uFF1A\uFF1B\uFF1F\uFF3D\uFF5D"
            + "\u3005\u301C\u303B\u309B\u309C\u309D\u309E\u30FB\u30FD\u30FE\uFF05\uFF61\uFF63\uFF64\uFF65\uFF9E\uFF9F"
    );

    // What ends no line there.
    private static readonly SearchValues<char> Opening = SearchValues.Create(
        "([{\"'\u00AB\u2018\u201C\u2039\u3008\u300A\u300C\u300E\u3010\u3014\u3016\u301D\uFF08\uFF3B\uFF5B\uFF62"
    );

    /// <summary>The shared instance; it holds no state.</summary>
    public static SimpleLineBreaker Instance { get; } = new();

    /// <inheritdoc/>
    public void FindBreaks(ReadOnlySpan<char> text, Span<LineBreakKind> breaks)
    {
        if (breaks.Length < text.Length)
            throw new ArgumentException("The span is shorter than the text.", nameof(breaks));
        // The first of a flag's two regional indicators was met.
        bool halfFlag = false;
        for (int i = 0; i < text.Length; i++)
        {
            breaks[i] = Kind(text, i);
            if (char.IsHighSurrogate(text[i]))
                continue;
            halfFlag = !halfFlag && IsRegionalIndicator(CodePointBefore(text, i));
            if (halfFlag && i + 1 < text.Length && IsRegionalIndicator(CodePointAt(text, i + 1)))
                breaks[i] = LineBreakKind.None;
        }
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
        if (IsSpace(c) || c is '\u200B' or '\u00AD' or '\uFFFC' || next == '\uFFFC')
            return LineBreakKind.Allowed;
        char before = i > 0 ? text[i - 1] : ' ';
        bool breaks = char.IsAscii(c) && char.IsAscii(next) ? BreaksAscii(before, c, next) : BreaksOther(text, i, before);
        return breaks ? LineBreakKind.Allowed : LineBreakKind.None;
    }

    // Between two ASCII characters: the whole of Chrome's table.
    private static bool BreaksAscii(char before, char c, char next) =>
        c switch
        {
            // Not in "-5", nor in "(-5)".
            '-' when char.IsAsciiDigit(next) => char.IsAsciiLetterOrDigit(before),
            '-' => BreaksBehindHyphen(next),
            '?' => next is not ('"' or '\'' or '/') && !IsAsciiClosing(next),
            _ => next is '(' or '<' or '[' or '{' && BeforeBracket.Contains(c),
        };

    // Behind a hyphen and before an ASCII character that is no digit.
    internal static bool BreaksBehindHyphen(char next) => next is not ('$' or '/') && !IsAsciiClosing(next);

    // Between two characters that are not both ASCII.
    private static bool BreaksOther(ReadOnlySpan<char> text, int i, char before)
    {
        char c = text[i];
        char next = text[i + 1];
        if (Closing.Contains(next) || Opening.Contains(c) || c == '\u200D' || ExtendsEmoji(CodePointAt(text, i + 1)))
            return false;
        if (c == '\u2014' && next == '\u2014')
            return false;
        // A quote stays with both its neighbours unless both are ideographs.
        if (IsQuote(next))
            return i + 2 < text.Length && IsIdeographic(CodePointBefore(text, i)) && IsIdeographic(CodePointAt(text, i + 2));
        if (IsQuote(c))
            return i > 0 && IsIdeographic(CodePointBefore(text, i - 1)) && IsIdeographic(CodePointAt(text, i + 1));
        // Behind a space each stays with the word after it. Only the ASCII hyphen may be a number's sign there, so a line may
        // end between the others and a number or a bracket.
        bool isHyphen =
            c is '-' or '\u2010' or '\u2013'
            && (!IsSpace(before) || c != '-' && (char.IsDigit(next) || IsPrefix(next) || next is '(' or '[' or '{'));
        if (isHyphen || next == '\u2014' || c is '\u2014' or '\u2026' or '!' or '?' or '/' or '|' or '}')
            return true;
        int baseEnd = c == '\uFE0F' && i > 0 ? i - 1 : i;
        return IsIdeographic(CodePointBefore(text, baseEnd))
            || IsIdeographic(CodePointAt(text, i + 1)) && (!IsPrefix(c) || Opening.Contains(next));
    }

    private static bool IsSpace(char c) =>
        c is ' ' or '\t' or '\u3000' or '\u1680' or (>= '\u2000' and <= '\u2006') or '\u2008' or '\u2009' or '\u200A' or '\u205F';

    // No break on either side: no-break spaces, the word joiner and the zero-width no-break space.
    private static bool IsGlue(char c) => c is '\u00A0' or '\u202F' or '\u2007' or '\u2060' or '\uFEFF' or '\u2011';

    // Joined to the character before it: the zero-width joiner, the emoji variation selector and the skin tones.
    private static bool ExtendsEmoji(int c) => c is 0x200D or 0xFE0F or (>= 0x1F3FB and <= 0x1F3FF);

    private static bool IsRegionalIndicator(int c) => c is >= 0x1F1E6 and <= 0x1F1FF;

    private static bool IsAsciiClosing(char c) => c is '!' or ')' or ',' or '.' or ':' or ';' or '?' or ']' or '}';

    private static bool IsQuote(char c) =>
        c is '"' or '\'' or '\u00AB' or '\u00BB' or '\u2018' or '\u2019' or '\u201C' or '\u201D' or '\u2039' or '\u203A';

    // A sign that stays with the ideograph after it, a plus or a currency's.
    private static bool IsPrefix(char c) =>
        c is '$' or '+' or '\\' or '\u00A3' or '\u00A5' or '\u00B1' or '\u20AC' or '\u2116' or '\u2212';

    private static int CodePointAt(ReadOnlySpan<char> text, int i) =>
        char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
            ? char.ConvertToUtf32(text[i], text[i + 1])
            : text[i];

    private static int CodePointBefore(ReadOnlySpan<char> text, int end) =>
        char.IsLowSurrogate(text[end]) && end > 0 && char.IsHighSurrogate(text[end - 1])
            ? char.ConvertToUtf32(text[end - 1], text[end])
            : text[end];

    // CJK ideographs and punctuation, kana, Hangul, full-width and half-width forms, flags and emoji: breaks may come
    // between any two of them.
    internal static bool IsIdeographic(int c) =>
        c
            is (>= 0x2E80 and <= 0x2FFF)
                or (>= 0x3001 and <= 0x4DBF)
                or (>= 0x4E00 and <= 0x9FFF)
                or (>= 0xAC00 and <= 0xD7AF)
                or (>= 0xF900 and <= 0xFAFF)
                or (>= 0xFF00 and <= 0xFF9F)
                or (>= 0x20000 and <= 0x3FFFF)
                or (>= 0x1F300 and <= 0x1FAFF)
        || IsRegionalIndicator(c);
}
