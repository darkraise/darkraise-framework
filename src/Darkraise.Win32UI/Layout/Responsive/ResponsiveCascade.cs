namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Pure mobile-first cascade. Resolution starts from the authored baseline and applies every rule
/// whose threshold is at or below the query width; the highest such threshold wins. Because the
/// baseline participates in every computation, narrowing reverts without any undo bookkeeping.
/// </summary>
public static class ResponsiveCascade
{
    /// <summary>The effective value of <paramref name="property"/> at <paramref name="queryWidth"/>.</summary>
    public static object? Resolve(
        IReadOnlyList<ResponsiveRule> rules,
        ResponsiveProperty property,
        int queryWidth,
        object? baseline
    )
    {
        object? result = baseline;
        int winning = -1;

        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule.Property != property || rule.MinWidth > queryWidth)
                continue;

            // >= rather than >, so a later declaration at the same threshold overrides an earlier one.
            if (rule.MinWidth >= winning)
            {
                winning = rule.MinWidth;
                result = rule.Value;
            }
        }

        return result;
    }

    /// <summary>
    /// The highest threshold active at <paramref name="queryWidth"/>, or -1 when none is.
    /// </summary>
    /// <remarks>
    /// Two widths sharing a bucket activate exactly the same rules, so a pass whose bucket is
    /// unchanged can skip resolution entirely. That is what keeps a continuous resize drag from
    /// reassigning every property on every WM_SIZE tick.
    /// </remarks>
    public static int Bucket(IReadOnlyList<ResponsiveRule> rules, int queryWidth)
    {
        int bucket = -1;
        for (int i = 0; i < rules.Count; i++)
        {
            int min = rules[i].MinWidth;
            if (min <= queryWidth && min > bucket)
                bucket = min;
        }
        return bucket;
    }
}
