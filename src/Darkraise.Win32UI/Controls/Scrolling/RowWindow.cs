namespace Darkraise.Win32UI.Controls.Scrolling;

using System;

/// <summary>
/// Pure "which rows does a scrolled, fixed-row-height viewport currently show" arithmetic — the
/// calculation every virtualized list in the framework (<see cref="Controls.TreeView"/>,
/// <see cref="Controls.ListBox"/>, <see cref="Controls.DataGrid"/>, <see cref="Controls.ComboBox"/>,
/// <see cref="Controls.MultiSelect"/>, <see cref="Controls.CascadeSelect"/>) used to hand-roll so it
/// only paints/measures the rows the user can actually see, independent of the total row count.
/// </summary>
public static class RowWindow
{
    /// <summary>
    /// Computes the row-index range currently intersecting a viewport <paramref name="viewportH"/>
    /// pixels tall, scrolled <paramref name="offset"/> pixels down, over <paramref name="count"/> rows
    /// each exactly <paramref name="rowH"/> pixels tall.
    ///
    /// <para><b><c>Last</c> is INCLUSIVE.</b> It is the index of the last row whose span overlaps the
    /// viewport — including a row that is only PARTIALLY visible at the bottom edge, so a caller that
    /// clips painting to the content area still paints (and clips) that row instead of leaving a gap.
    /// A caller that wants an EXCLUSIVE bound (a <c>for (i = First; i &lt; Last; ...)</c> loop) or an
    /// extra row of overscan past the fold uses <c>Last + 1</c> (or <c>Last + n</c>).</para>
    ///
    /// <para>Neither <c>First</c> nor <c>Last</c> is clamped against <paramref name="count"/> beyond
    /// the <paramref name="count"/> &lt;= 0 case below — callers already own that clamp (a loop
    /// condition, or their own <c>Math.Min(count, ...)</c>), and clamping it here would silently wrap a
    /// stale <paramref name="offset"/> (e.g. one left over from a larger item count, sampled before the
    /// next scroll re-clamps it) back into range instead of correctly producing an empty window.</para>
    ///
    /// <para><paramref name="count"/> &lt;= 0 (or a non-positive <paramref name="rowH"/>) returns
    /// <c>(0, -1)</c> — <c>First</c> &gt; <c>Last</c>, so a caller's own <c>for (i = First; i &lt;=
    /// Last; ...)</c> loop already skips it with no separate empty-count guard needed.</para>
    /// </summary>
    public static (int First, int Last) Compute(int offset, int viewportH, int rowH, int count)
    {
        if (count <= 0 || rowH <= 0)
            return (0, -1);

        int first = Math.Max(0, offset / rowH);
        int last = Math.Max(first, (offset + viewportH) / rowH);
        return (first, last);
    }
}
