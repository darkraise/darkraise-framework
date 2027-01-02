namespace Darkraise.Inference.Running;

/// <summary>Keeps a translation from writing the same group of tokens three times in a row.</summary>
internal static class RepetitionBan
{
    /// <summary>The most tokens that are forbidden at the same time.</summary>
    internal const int MostTokens = LongestGroup;

    private const int LongestGroup = 16;

    /// <summary>Bans each token that would end the third of three equal groups.</summary>
    /// <param name="logits">The logits of the next token.</param>
    /// <param name="last">The last token that was written.</param>
    /// <param name="length">The tokens that were written.</param>
    internal static void Apply(LogitRow logits, Written last, int length)
    {
        Span<int> recent = stackalloc int[3 * LongestGroup - 1];
        recent = recent[..Math.Min(recent.Length, length)];
        Written token = last;
        for (int i = 0; i < recent.Length; i++, token = token.Previous!)
            recent[i] = token.Column;

        for (int group = 1; 3 * group - 1 <= recent.Length; group++)
        {
            // The next token would complete the third group, so all of the other places have to agree already.
            int compared = 2 * group - 1;
            if (recent[..compared].SequenceEqual(recent.Slice(group, compared)))
                logits.Ban(recent[group - 1]);
        }
    }
}
