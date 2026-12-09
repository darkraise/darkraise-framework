namespace Darkraise.Win32UI.Builder;

using Darkraise.Assets;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="ThumbnailGrid"/>.</summary>
public class ThumbnailGridBuilder : ViewBuilder<ThumbnailGrid, ThumbnailGridBuilder>
{
    public ThumbnailGridBuilder()
        : base(new ThumbnailGrid()) { }

    /// <summary>Sets the number of items.</summary>
    public ThumbnailGridBuilder ItemCount(int count)
    {
        Control.ItemCount = count;
        return this;
    }

    /// <summary>Sets the name shown for an item.</summary>
    public ThumbnailGridBuilder ItemLabel(Func<int, string> label)
    {
        Control.ItemLabel = label;
        return this;
    }

    /// <summary>Sets the secondary text shown at the end of an item's row in the list view.</summary>
    public ThumbnailGridBuilder ItemDetail(Func<int, string?> detail)
    {
        Control.ItemDetail = detail;
        return this;
    }

    /// <summary>Sets the glyph an item shows in place of a thumbnail; an item with one is never asked for a thumbnail.</summary>
    public ThumbnailGridBuilder ItemGlyph(Func<int, IconKind?> glyph)
    {
        Control.ItemGlyph = glyph;
        return this;
    }

    /// <summary>Sets what produces an item's thumbnail from its index, the largest dimension wanted and a token.</summary>
    public ThumbnailGridBuilder ThumbnailLoader(Func<int, int, CancellationToken, Task<ThumbnailResult>> loader)
    {
        Control.ThumbnailLoader = loader;
        return this;
    }

    /// <summary>Sets the layout: tiles in columns, or one compact row per item.</summary>
    public ThumbnailGridBuilder View(ThumbnailGridView view)
    {
        Control.View = view;
        return this;
    }

    /// <summary>Sets the side of a thumbnail in the grid view.</summary>
    public ThumbnailGridBuilder ThumbnailSize(int size)
    {
        Control.ThumbnailSize = size;
        return this;
    }

    /// <summary>Sets whether one item or many can be selected.</summary>
    public ThumbnailGridBuilder SelectionMode(ListSelectionMode mode)
    {
        Control.SelectionMode = mode;
        return this;
    }

    /// <summary>Sets the line shown in place of the items when there are none.</summary>
    public ThumbnailGridBuilder EmptyText(string? text)
    {
        Control.EmptyText = text;
        return this;
    }

    /// <summary>Shows static placeholders in place of the items and ignores input.</summary>
    public ThumbnailGridBuilder Busy(bool busy = true)
    {
        Control.IsBusy = busy;
        return this;
    }

    /// <summary>Shows or hides the control's own border.</summary>
    public ThumbnailGridBuilder ShowBorder(bool show = true)
    {
        Control.ShowBorder = show;
        return this;
    }

    /// <summary>Sets what builds the menu of a right-click from the item under the pointer, or -1 for the empty area.</summary>
    public ThumbnailGridBuilder ItemContextMenu(Func<int, ContextMenu?> menu)
    {
        Control.ItemContextMenu = menu;
        return this;
    }

    /// <summary>Invokes the handler after the selection or the current item changed.</summary>
    public ThumbnailGridBuilder OnSelectionChanged(Action handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }

    /// <summary>Invokes the handler with the item that was double-clicked, or current when Enter was pressed.</summary>
    public ThumbnailGridBuilder OnItemActivated(Action<int> handler)
    {
        Control.ItemActivated += handler;
        return this;
    }

    /// <summary>Invokes the handler on a right-click with the item under the pointer, or -1 for the empty area.</summary>
    public ThumbnailGridBuilder OnItemRightClicked(Action<int> handler)
    {
        Control.ItemRightClicked += handler;
        return this;
    }

    /// <summary>Invokes the handler with the new thumbnail size after it changed.</summary>
    public ThumbnailGridBuilder OnThumbnailSizeChanged(Action<int> handler)
    {
        Control.ThumbnailSizeChanged += handler;
        return this;
    }
}
