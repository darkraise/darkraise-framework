namespace Darkraise.Win32UI.Controls;

/// <summary>How a <see cref="Resizable"/> draws the band between its panes.</summary>
public enum ResizeHandleStyle
{
    /// <summary>A hairline, with optional grip dots.</summary>
    Line,

    /// <summary>Nothing at rest, so the panes read as separate islands on the background; the band tints on
    /// hover and drag.</summary>
    Gap,
}
