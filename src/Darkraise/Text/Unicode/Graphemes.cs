namespace Darkraise.Text.Unicode;

/// <summary>Extended grapheme clusters by UAX #29 (Unicode 16.0), Indic_Conjunct_Break included.</summary>
public static class Graphemes
{
    /// <summary>
    /// Enumerates the extended grapheme clusters of a text, each a <see cref="TextRange"/> of UTF-16 code units; a
    /// surrogate pair is never split, and a lone surrogate is a cluster of its own unless a later rule joins it (it is
    /// a control by Grapheme_Cluster_Break). Empty text has no cluster. The enumerator allocates nothing.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Checked every 4,096 code units.</param>
    /// <exception cref="OperationCanceledException">The token was cancelled, here or during the enumeration.</exception>
    public static GraphemeEnumerator Enumerate(ReadOnlySpan<char> text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new GraphemeEnumerator(text, cancellationToken);
    }
}
