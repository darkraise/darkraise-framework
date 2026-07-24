namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Everything a DataGrid custom-paint column needs to draw one cell. Built per visible cell
/// per frame, so it is a readonly struct to keep the paint loop allocation-free.
/// </summary>
public readonly struct DataGridCellPaintContext
{
    /// <summary>The drawing surface — draw the cell's foreground with this.</summary>
    public IDrawingContext Context { get; init; }

    /// <summary>The full cell rectangle in grid-local coordinates.</summary>
    public Rectangle Bounds { get; init; }

    /// <summary>
    /// The grid's effective horizontal cell inset — <see cref="DataGrid.CellPadding"/> when set,
    /// otherwise the theme density default — to line up with text columns.
    /// </summary>
    public int Padding { get; init; }

    /// <summary>The bound row item for this cell.</summary>
    public object RowItem { get; init; }

    /// <summary>Source row index (matches the bound data order, not the sorted display order).</summary>
    public int RowIndex { get; init; }

    public int ColumnIndex { get; init; }
    public bool IsSelected { get; init; }
    public bool IsRowHovered { get; init; }
    public bool Enabled { get; init; }

    /// <summary>
    /// Whether this cell can enter edit mode — the SAME grid+column gate <c>DataGrid.CanEditColumn</c>
    /// uses (grid-level <c>IsReadOnly</c> AND the column's own <c>Editable</c>/<c>IsReadOnly</c>), so a
    /// custom painter never has to re-derive editability from the column alone.
    /// </summary>
    public bool Editable { get; init; }

    /// <summary>Live theme colors. Equivalent to the global <c>ThemeManager.Current</c>.</summary>
    public ThemeTokens Tokens { get; init; }

    /// <summary>Themed text rendering. Equivalent to the global <c>ThemeRenderer.Instance</c>.</summary>
    public ThemeRenderer Renderer { get; init; }

    /// <summary>Pointer position relative to <see cref="Bounds"/>, or null when the pointer is not over this cell.</summary>
    public (int X, int Y)? MousePosition { get; init; }
}
