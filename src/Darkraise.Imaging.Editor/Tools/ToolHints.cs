using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The status line's hints (redesign spec §5.5): what the next press or drag does with the keys held now. Each
/// sentence states what the controller's own code does with that modifier, so a hint never promises a gesture
/// the tool does not have — a tool that gains one changes its sentence here too.
/// </summary>
internal static class ToolHints
{
    /// <summary>The Slice tool on a read-only document, where only its selecting clicks run.</summary>
    public const string SliceReadOnly =
        "Click selects a region; Shift or Ctrl extends. Regions cannot be drawn, moved or resized here.";

    public static string For(ToolId id, KeyModifiers modifiers)
    {
        bool alt = (modifiers & KeyModifiers.Alt) != 0;
        return id switch
        {
            ToolId.Move => alt ? "Drag to duplicate the layer and move the copy." : "Drag to move. Alt duplicates first.",
            ToolId.MarqueeRect or ToolId.MarqueeRoundedRect or ToolId.MarqueeEllipse or ToolId.Lasso => Selection(
                "Drag",
                SelectionCombineMode.Replace,
                modifiers
            ),
            ToolId.PolygonLasso => Selection("Click points", SelectionCombineMode.Replace, modifiers),
            ToolId.Wand => Selection("Click", SelectionCombineMode.Replace, modifiers),
            ToolId.Crop => "Drag to draw the crop frame.",
            ToolId.Brush => "Drag to paint. [ and ] change the size.",
            ToolId.Pencil => "Drag to draw hard-edged pixels. [ and ] change the size.",
            ToolId.Eraser => "Drag to erase. [ and ] change the size.",
            ToolId.Clone => alt ? "Click to set the source point." : "Drag to paint from the source. Alt-click sets the source.",
            ToolId.HealingBrush => alt
                ? "Click to set the source point."
                : "Drag to heal from the source. Alt-click sets the source.",
            ToolId.SpotHeal => "Drag over a blemish to heal it.",
            ToolId.Type => "Click to start typing.",
            ToolId.Gradient => "Drag to draw a gradient.",
            ToolId.PaintBucket => "Click to fill similar colors.",
            ToolId.Eyedropper => alt
                ? "Click to pick the background color."
                : "Click to pick the foreground color. Alt picks the background.",
            ToolId.Shapes => Shape(modifiers),
            ToolId.Hand => "Drag to pan the view.",
            ToolId.Zoom => alt ? "Click to zoom out." : "Click to zoom in. Alt zooms out.",
            ToolId.Slice => "Drag to draw a region. Click selects; Shift or Ctrl extends. Arrows nudge by 1, Shift by 10.",
            _ => "",
        };
    }

    /// <summary>
    /// A selection tool's hint. The held keys pick the combine mode exactly as the press will latch it
    /// (<see cref="SelectionModeState.Resolve"/>), over the mode the strip has set.
    /// </summary>
    public static string Selection(string gesture, SelectionCombineMode baseMode, KeyModifiers modifiers) =>
        SelectionModeState.Resolve(baseMode, modifiers) switch
        {
            SelectionCombineMode.Add => $"{gesture} to add to the selection.",
            SelectionCombineMode.Subtract => $"{gesture} to subtract from the selection.",
            SelectionCombineMode.Intersect => $"{gesture} to intersect with the selection.",
            _ => $"{gesture} to make a selection. Shift adds, Alt subtracts.",
        };

    /// <summary>Free Transform's chords as <c>FreeTransformController</c> and <c>TransformHandles</c> read them.</summary>
    public static string Transform(KeyModifiers modifiers) =>
        modifiers switch
        {
            KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift => "Drag a corner to set the perspective.",
            KeyModifiers.Ctrl => "Drag a corner to distort, or an edge to skew.",
            KeyModifiers.Ctrl | KeyModifiers.Alt => "Drag a corner to scale from the center, or an edge to skew.",
            KeyModifiers.Ctrl | KeyModifiers.Shift => "Drag a corner to scale in proportion, or an edge to skew.",
            _ when (modifiers & KeyModifiers.Alt) != 0 => "Drag a handle to scale from the center.",
            _ when (modifiers & KeyModifiers.Shift) != 0 => "Drag a corner to scale in proportion.",
            _ => "Drag a handle to scale, or inside to move. Ctrl distorts, Alt scales from the center.",
        };

    private static string Shape(KeyModifiers modifiers) =>
        ((modifiers & KeyModifiers.Shift) != 0, (modifiers & KeyModifiers.Alt) != 0) switch
        {
            (true, true) => "Drag to draw a constrained shape from the center.",
            (true, false) => "Drag to draw a constrained shape.",
            (false, true) => "Drag to draw a shape from the center.",
            _ => "Drag to draw a shape. Shift constrains, Alt draws from the center.",
        };
}
