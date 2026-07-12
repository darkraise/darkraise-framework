namespace Darkraise.Win32UI.Core;

/// <summary>
/// Pure index arithmetic for the roving-focus/selection keyboard navigation shared by
/// <see cref="Controls.RadioGroup"/> (roving selection), <see cref="Controls.SegmentedControl"/>
/// (arrow-moves-selection), and <see cref="Controls.ButtonGroup"/> (Left/Right focus convenience).
/// Every method takes an <c>isEnabled</c> predicate so the helper never needs to know what
/// "disabled" means for a particular control.
/// </summary>
internal static class RovingIndex
{
    /// <summary>
    /// Step <paramref name="current"/> by <paramref name="delta"/> (±1) to the next index for which
    /// <paramref name="isEnabled"/> is true. When <paramref name="wrap"/> is true, stepping past an
    /// end continues from the other end; when false, stepping past an end yields no movement.
    /// Returns -1 when no enabled index exists in the requested direction (including when
    /// <paramref name="count"/> is 0 or every candidate is disabled).
    /// </summary>
    public static int Move(int count, int current, int delta, bool wrap, Func<int, bool> isEnabled)
    {
        if (count <= 0 || delta == 0)
            return -1;

        for (int step = 1; step <= count; step++)
        {
            int idx = current + delta * step;
            if (wrap)
                idx = ((idx % count) + count) % count;
            else if (idx < 0 || idx >= count)
                return -1;

            if (isEnabled(idx))
                return idx;
        }

        return -1;
    }

    /// <summary>First index for which <paramref name="isEnabled"/> is true, or -1 if none.</summary>
    public static int First(int count, Func<int, bool> isEnabled)
    {
        for (int i = 0; i < count; i++)
            if (isEnabled(i))
                return i;
        return -1;
    }

    /// <summary>Last index for which <paramref name="isEnabled"/> is true, or -1 if none.</summary>
    public static int Last(int count, Func<int, bool> isEnabled)
    {
        for (int i = count - 1; i >= 0; i--)
            if (isEnabled(i))
                return i;
        return -1;
    }
}
