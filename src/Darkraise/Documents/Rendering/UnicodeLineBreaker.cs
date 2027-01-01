using System.Buffers;
using System.Globalization;
using Darkraise.Layout.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Documents.Rendering;

/// <summary>Finds where lines may break by UAX #14, in every script the standard's rules cover.</summary>
/// <remarks>
/// Thai, Lao, Khmer and Burmese break only at their spaces: the standard leaves their words to a dictionary. A small kana and
/// a prolonged sound mark may start a line, as in browsers; the standard's default is the strict rule. Beside Hebrew letters
/// lines end as in browsers where they differ from the standard: behind a tab, a soft hyphen, and a hyphen in front of an ASCII
/// character, which its rule LB21a keeps together, and not behind a hyphen that a Hebrew word begins with.
/// </remarks>
public sealed class UnicodeLineBreaker : ILineBreaker
{
    private UnicodeLineBreaker() { }

    /// <summary>The breaker. It keeps nothing and may be used by many threads at once.</summary>
    public static UnicodeLineBreaker Instance { get; } = new();

    /// <inheritdoc/>
    public void FindBreaks(ReadOnlySpan<char> text, Span<LineBreakKind> breaks)
    {
        if (breaks.Length < text.Length)
            throw new ArgumentException("The span is shorter than the text.", nameof(breaks));
        breaks[..text.Length].Clear();
        foreach (LineBreakOpportunity found in new LineBreakEnumerator(text, default, breaksBeforeSmallKana: true))
        {
            // The end of the text is one too; whether a line ends there is the layout's to say.
            if (found.Index > 0 && (found.Index < text.Length || text[^1] == '\n'))
                breaks[found.Index - 1] = found.Mandatory ? LineBreakKind.Mandatory : LineBreakKind.Allowed;
        }
        if (text.ContainsAnyInRange(FirstHebrew, LastHebrew))
            SetBesideHebrew(text, breaks);
    }

    // The letters, and the points and marks on them.
    private const char FirstHebrew = '\u0591';
    private const char LastHebrew = '\u05F2';

    private static readonly SearchValues<char> Ends = SearchValues.Create("\t-\u00AD\u2010");

    private static void SetBesideHebrew(ReadOnlySpan<char> text, Span<LineBreakKind> breaks)
    {
        int next;
        for (int i = -1; (next = text[(i + 1)..].IndexOfAny(Ends)) >= 0; )
        {
            i += 1 + next;
            if (i + 1 == text.Length)
                return;
            if (text[i] is '-' or '\u2010' && (i == 0 || EndsWord(text[i - 1])))
            {
                // What stands on the hyphen stays with it.
                int last = i;
                while (last + 1 < text.Length && IsOnLetter(text[last + 1]))
                    last++;
                if (last + 1 < text.Length && IsHebrew(text[last + 1]))
                    breaks[last] = LineBreakKind.None;
            }
            else if (breaks[i] == LineBreakKind.None && IsBehindHebrew(text, i) && EndsLineBefore(text[i], text[i + 1]))
                breaks[i] = LineBreakKind.Allowed;
        }
    }

    private static bool EndsLineBefore(char end, char next) =>
        end switch
        {
            '\t' => !char.IsWhiteSpace(next) || next == '\u00A0',
            '-' => next is > ' ' and < '\u007F' && !char.IsAsciiDigit(next) && SimpleLineBreaker.BreaksBehindHyphen(next),
            '\u00AD' => char.IsLetterOrDigit(next),
            _ => false,
        };

    private static bool IsBehindHebrew(ReadOnlySpan<char> text, int at)
    {
        int before = at - 1;
        while (before >= 0 && IsDirectionMark(text[before]))
            before--;
        return before >= 0 && IsHebrew(text[before]);
    }

    private static bool IsHebrew(char c) => c is >= FirstHebrew and <= LastHebrew;

    private static bool IsOnLetter(char c) => char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || IsDirectionMark(c);

    private static bool IsDirectionMark(char c) =>
        c is '\u061C' or '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

    private static bool EndsWord(char c) => char.IsWhiteSpace(c) || c is '\u200B' or '\uFFFC';
}
