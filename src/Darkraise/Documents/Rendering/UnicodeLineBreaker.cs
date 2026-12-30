using Darkraise.Layout.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Documents.Rendering;

/// <summary>Finds where lines may break by UAX #14, in every script the standard's rules cover.</summary>
/// <remarks>Thai, Lao, Khmer and Burmese break only at their spaces: the standard leaves their words to a dictionary.</remarks>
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
    }
}
