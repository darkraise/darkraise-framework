using Darkraise.Inference.Constraints;

namespace Darkraise.Tests.Inference.Constraints;

internal static partial class Vocabulary
{
    /// <summary>The tokens that <see cref="GrammarMatcher.Apply"/> leaves.</summary>
    public static int[] Allowed(GrammarMatcher matcher, int columns)
    {
        float[] logits = new float[columns];
        bool any = matcher.Apply(logits);
        int[] allowed = [.. Enumerable.Range(0, columns).Where(i => logits[i] == 0)];
        Assert.Equal(any, allowed.Length > 0);
        return allowed;
    }
}
