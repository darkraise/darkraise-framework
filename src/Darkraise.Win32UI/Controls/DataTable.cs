namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Table abstraction mirroring the web template's <c>data-table/</c>
/// package — a higher-level wrapper around the existing
/// <see cref="DataGrid"/> that bundles sort / filter / pagination
/// affordances.
/// </summary>
/// <remarks>
/// First-cut: thin subclass on <see cref="DataGrid"/>. The full
/// abstraction (column auto-detection from a typed record schema,
/// inline filter inputs, pagination control wired to the existing
/// <see cref="Pagination"/>) lands in a focused follow-up since each
/// piece has its own design surface.
/// </remarks>
public class DataTable : DataGrid
{
}
