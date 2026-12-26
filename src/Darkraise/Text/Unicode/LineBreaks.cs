namespace Darkraise.Text.Unicode;

/// <summary>Line break opportunities by UAX #14's default rules (Unicode 16.0).</summary>
public static class LineBreaks
{
    /// <summary>
    /// Enumerates the line break opportunities of a text by rules LB1 to LB31, without tailoring: AI, SG and XX
    /// resolve to AL, CJ to NS, and SA to CM for General_Category Mn and Mc and to AL otherwise (rule LB1), so a Thai,
    /// Lao, Khmer or Myanmar word gives no opportunity inside it. Each opportunity is a UTF-16 code-unit index; a
    /// surrogate pair is never split, and a lone surrogate is an AL character. The last opportunity is the text's
    /// length (rule LB3); empty text has none. The enumerator allocates nothing.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Checked every 4,096 code units.</param>
    /// <exception cref="OperationCanceledException">The token was cancelled, here or during the enumeration.</exception>
    public static LineBreakEnumerator Enumerate(ReadOnlySpan<char> text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new LineBreakEnumerator(text, cancellationToken);
    }
}
