namespace Darkraise.Win32UI.Controls;

internal static class BreadcrumbCollapse
{
    /// <summary>
    /// Decide which breadcrumb segments stay visible when the full set is wider than
    /// <paramref name="available"/>. Returns ordered items: a segment index (&gt;= 0) to show, or
    /// -1 for a collapsed-middle "…" chip. The first (root) and last segment are always kept; middle
    /// segments are added back from the end inward until the chips + separators (+ one ellipsis when
    /// any are dropped) fit. With two or fewer segments returns every index unchanged. When not even
    /// "root › … › last" fits, returns [first, -1, last] — root, ellipsis, and the current-folder
    /// chip (the latter hard-clipped to the bar width by the renderer; no trailing ellipsis).
    /// </summary>
    internal static IReadOnlyList<int> Collapse(
        IReadOnlyList<float> chipWidths,
        float separatorWidth,
        float ellipsisWidth,
        float available
    )
    {
        int n = chipWidths.Count;
        if (n <= 2)
        {
            var all = new List<int>(n);
            for (int i = 0; i < n; i++)
                all.Add(i);
            return all;
        }

        int first = 0;
        int last = n - 1;

        float full = (n - 1) * separatorWidth;
        for (int i = 0; i < n; i++)
            full += chipWidths[i];
        if (full <= available)
        {
            var all = new List<int>(n);
            for (int i = 0; i < n; i++)
                all.Add(i);
            return all;
        }

        // Collapsed layout: "root › … › [middle tail…] › last". Minimal is just root + … + last.
        float minimal = chipWidths[first] + separatorWidth + ellipsisWidth + separatorWidth + chipWidths[last];
        if (minimal > available)
            return new List<int> { first, -1, last }; // keep the current folder (hard-clipped), don't drop it

        var tail = new List<int> { last };
        float used = minimal;
        for (int i = last - 1; i > first; i--)
        {
            float add = separatorWidth + chipWidths[i];
            if (used + add <= available)
            {
                tail.Insert(0, i);
                used += add;
            }
            else
            {
                break; // keep the tail contiguous nearest the current folder
            }
        }

        var result = new List<int> { first, -1 };
        result.AddRange(tail);
        return result;
    }
}
