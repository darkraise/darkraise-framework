namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A menu's row positions as a prefix sum of the row heights, so a long menu finds the top of a row with one read and
/// the row at a point with a binary search, instead of walking every row above it. Separators are shorter than rows,
/// which is why the positions are summed rather than multiplied. Built once per opening: an open menu's items do not
/// change.
/// </summary>
internal sealed class MenuRowLayout
{
    private readonly IReadOnlyList<MenuItem> _items;
    private readonly int[] _tops;

    public MenuRowLayout(IReadOnlyList<MenuItem> items, int itemHeight, int separatorHeight)
    {
        _items = items;
        _tops = new int[items.Count + 1];
        for (int i = 0; i < items.Count; i++)
            _tops[i + 1] = _tops[i] + (items[i].IsSeparator ? separatorHeight : itemHeight);
    }

    /// <summary>Rows, separators included.</summary>
    public int Count => _tops.Length - 1;

    /// <summary>Height of every row together.</summary>
    public int TotalHeight => _tops[^1];

    /// <summary>Top of row <paramref name="index"/>, measured from the first row's top; <see cref="TotalHeight"/> past the last row.</summary>
    public int Top(int index) => _tops[Math.Clamp(index, 0, Count)];

    public int RowHeight(int index) => Top(index + 1) - Top(index);

    /// <summary>The row whose span holds <paramref name="y"/>, separators included; -1 above the first row or below the last.</summary>
    public int RowAt(int y)
    {
        if (y < 0 || y >= TotalHeight)
            return -1;
        int lo = 0,
            hi = Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_tops[mid] <= y)
                lo = mid;
            else
                hi = mid - 1;
        }
        return lo;
    }

    /// <summary><see cref="RowAt"/>, but -1 over a separator: the item a pointer at <paramref name="y"/> would act on.</summary>
    public int IndexAt(int y)
    {
        int row = RowAt(y);
        return row >= 0 && row < _items.Count && !_items[row].IsSeparator ? row : -1;
    }
}
