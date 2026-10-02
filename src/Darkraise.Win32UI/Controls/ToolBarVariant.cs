namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Visual chrome recipe for <see cref="ToolBar"/> — background, hairline edges, radius, and shadow in
/// <see cref="ToolBar.ComputeBoxStyle"/>; bar thickness in <see cref="ToolBar.MeasureOverride"/>; and the
/// size <see cref="ToolBar.AddToggleGroup"/> gives its <see cref="SegmentedControl"/>.
/// </summary>
public enum ToolBarVariant
{
    /// <summary>
    /// SurfaceHeader fill, a single trailing hairline (bottom when horizontal, right when vertical), and
    /// Sm toggle groups. The pre-variant recipe — byte-identical to <see cref="ToolBar"/> before this axis existed.
    /// </summary>
    Default,

    /// <summary>No fill, no hairline, no shadow — blends into whatever surface hosts the bar.</summary>
    Flat,

    /// <summary>
    /// A full border on all four edges at the theme's own radius, like a <see cref="Card"/>. For a bar
    /// that sits INSIDE a form rather than above a document: a single trailing hairline reads as a
    /// divider between two regions, which is wrong when the bar belongs to the one control under it.
    /// </summary>
    Card,

    /// <summary>SurfaceHeader fill with rounded corners and a Raise1 shadow instead of a hairline — a floating strip.</summary>
    Elevated,

    /// <summary>
    /// The Visual Studio look: Surface2 fill with hairlines on BOTH cross-axis edges (not just the
    /// trailing one), a compact ControlHeightSm-based thickness, and Sm toggle groups.
    /// </summary>
    Ide,
}
