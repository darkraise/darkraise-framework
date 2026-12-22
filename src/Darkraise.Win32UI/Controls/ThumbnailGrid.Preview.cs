namespace Darkraise.Win32UI.Controls;

/// <summary>Hover previews: the host learns which item the pointer is over and plays frames in that item's well.</summary>
public partial class ThumbnailGrid
{
    /// <summary>The item under the pointer, or -1.</summary>
    public int HoveredIndex => _hovered;

    /// <summary>Raised when the pointer moves onto another item (or off every item, with -1).</summary>
    public event Action<int>? HoveredChanged;

    /// <summary>
    /// Shows <paramref name="bgraPremultiplied"/> in the item's well in place of its thumbnail, until it is called
    /// with null: the host plays an animated asset's frames this way while the item is hovered. Each frame should be
    /// its own array, kept for as long as it may be shown: the drawing context caches an upload by the array.
    /// </summary>
    public void ShowPreviewFrame(int index, byte[]? bgraPremultiplied, int width, int height)
    {
        if (!_cells.TryGetValue(index, out Cell? cell))
            return;
        cell.Preview = bgraPremultiplied is null || width <= 0 || height <= 0 ? null : (bgraPremultiplied, width, height);
        Invalidate();
    }

    /// <summary>Where an item is drawn, in the control's own pixels (scrolled as shown); null for an index out of range.</summary>
    public Layout.Rectangle? ItemBounds(int index) =>
        (uint)index < (uint)_itemCount ? ItemRect(Measure(), index, _scroller.Offset) : null;

    /// <summary>True while the item shows a preview frame instead of its thumbnail.</summary>
    public bool IsPreviewing(int index) => _cells.TryGetValue(index, out Cell? cell) && cell.Preview is not null;
}
