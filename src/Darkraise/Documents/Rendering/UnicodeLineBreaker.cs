using Darkraise.Layout.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Documents.Rendering;

/// <summary>Finds where lines may break by UAX #14, in every script the standard's rules cover.</summary>
/// <remarks>
/// Thai, Lao, Khmer and Burmese break only at their spaces: the standard leaves their words to a dictionary. Behind a Hebrew letter
/// a soft hyphen, a tab, and a hyphen in front of a Latin letter end a line as in browsers, where the standard's rule LB21a does
/// not.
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
        foreach (LineBreakOpportunity found in LineBreaks.Enumerate(text))
        {
            // The end of the text is one too; whether a line ends there is the layout's to say.
            if (found.Index > 0 && (found.Index < text.Length || text[^1] == '\n'))
                breaks[found.Index - 1] = found.Mandatory ? LineBreakKind.Mandatory : LineBreakKind.Allowed;
        }
        int hebrew = text.IndexOfAnyInRange(FirstHebrew, LastHebrew);
        if (hebrew >= 0)
            AddBehindHyphens(text, hebrew, breaks);
    }

    // The letters, and the points and marks on them.
    private const char FirstHebrew = '\u0591';
    private const char LastHebrew = '\u05F2';

    private static void AddBehindHyphens(ReadOnlySpan<char> text, int from, Span<LineBreakKind> breaks)
    {
        for (int i = from + 1; i + 1 < text.Length; i++)
            if (
                text[i] is '\u00AD' or '\t' or '-'
                && text[i - 1] is >= FirstHebrew and <= LastHebrew
                && breaks[i] == LineBreakKind.None
                && (text[i] == '-' ? char.IsAsciiLetter(text[i + 1]) : char.IsLetterOrDigit(text[i + 1]))
            )
                breaks[i] = LineBreakKind.Allowed;
    }
}
