namespace Darkraise.Layout.Text;

/// <summary>Finds where a paragraph's text may break between lines, before the CSS line-breaking properties apply.</summary>
public interface ILineBreaker
{
    /// <summary>Finds the break opportunities of a paragraph's text.</summary>
    /// <param name="text">The text, after white-space processing; U+FFFC stands for an atomic inline.</param>
    /// <param name="breaks">Receives, for each UTF-16 unit, the kind of break after it; at least <c>text.Length</c> long.</param>
    /// <exception cref="ArgumentException"><paramref name="breaks"/> is shorter than <paramref name="text"/>.</exception>
    void FindBreaks(ReadOnlySpan<char> text, Span<LineBreakKind> breaks);
}
