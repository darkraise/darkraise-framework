namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Everything a DataGrid custom column-header painter needs to draw one header cell (a select-all
/// checkbox, an icon, a button, a link, …). Built per header cell per frame, so it is a readonly
/// struct to keep the paint loop allocation-free.
/// </summary>
public readonly struct DataGridHeaderPaintContext
{
    /// <summary>The drawing surface — draw the header cell's content with this.</summary>
    public IDrawingContext Context { get; init; }

    /// <summary>The full header cell rectangle in grid-local coordinates.</summary>
    public Rectangle Bounds { get; init; }

    /// <summary>
    /// The grid's effective horizontal header inset — <see cref="DataGrid.HeaderPadding"/> when set,
    /// otherwise <see cref="DataGrid.CellPadding"/>, otherwise the theme density default. Lines up
    /// with the body cells unless <see cref="DataGrid.HeaderPadding"/> overrides it.
    /// </summary>
    public int Padding { get; init; }

    public int ColumnIndex { get; init; }

    /// <summary>The column's <see cref="DataGridColumn.Header"/> string (for painters that still want it).</summary>
    public string Header { get; init; }

    /// <summary>The column's current sort state, so a custom header can draw its own sort indicator.</summary>
    public SortDirection? SortDirection { get; init; }

    public bool IsHovered { get; init; }
    public bool Enabled { get; init; }

    /// <summary>Live theme colors. Equivalent to the global <c>ThemeManager.Current</c>.</summary>
    public ThemeTokens Tokens { get; init; }

    /// <summary>Themed text rendering. Equivalent to the global <c>ThemeRenderer.Instance</c>.</summary>
    public ThemeRenderer Renderer { get; init; }

    /// <summary>Pointer position relative to <see cref="Bounds"/>, or null when not over this header cell.</summary>
    public (int X, int Y)? MousePosition { get; init; }
}
