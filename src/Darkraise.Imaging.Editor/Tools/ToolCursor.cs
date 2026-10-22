using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using PointF = System.Drawing.PointF;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// A tool's cursor as a value: the glyph, its hotspot in the 24-unit icon grid, and an optional badge.
/// <see cref="ToolCursorCache"/> turns it into a <see cref="CustomCursor"/>; keeping the controllers on values
/// keeps them testable without Direct2D.
/// </summary>
public readonly record struct ToolCursor(CursorGlyph Glyph, PointF Hotspot, CursorGlyph? Badge = null)
{
    public ToolCursor WithBadge(IconKind badge) => this with { Badge = CursorGlyph.Icon(badge) };
}

/// <summary>Every cursor the editor's tools show (spec §4), kept in one place so the table lives in one file.</summary>
public static class ToolCursors
{
    private static readonly PointF Centre = new(12, 12);

    public static readonly ToolCursor Cross = new(CursorGlyph.Painted(EditorGlyphs.PreciseCross), Centre);
    public static readonly ToolCursor Move = new(CursorGlyph.Icon(IconKind.MousePointer2), new(4, 4.7f));
    public static readonly ToolCursor MoveDuplicate = Move.WithBadge(IconKind.Copy);
    public static readonly ToolCursor Lasso = new(CursorGlyph.Icon(IconKind.Lasso), new(7, 22));
    public static readonly ToolCursor PolygonLasso = new(CursorGlyph.Icon(IconKind.Spline), new(5, 19));
    public static readonly ToolCursor Wand = new(CursorGlyph.Icon(IconKind.Wand), new(15, 9));
    public static readonly ToolCursor Crop = new(CursorGlyph.Icon(IconKind.Crop), new(6, 6));
    public static readonly ToolCursor PaintBucket = new(CursorGlyph.Icon(IconKind.PaintBucket), new(20, 22));
    public static readonly ToolCursor Eyedropper = new(CursorGlyph.Icon(IconKind.Pipette), new(2, 22));
    public static readonly ToolCursor Hand = new(CursorGlyph.Icon(IconKind.Hand), Centre);
    public static readonly ToolCursor HandGrab = new(CursorGlyph.Icon(IconKind.HandGrab), Centre);
    public static readonly ToolCursor ZoomIn = new(CursorGlyph.Icon(IconKind.ZoomIn), new(11, 11));
    public static readonly ToolCursor ZoomOut = new(CursorGlyph.Icon(IconKind.ZoomOut), new(11, 11));
    public static readonly ToolCursor SourcePick = new(CursorGlyph.Icon(IconKind.Crosshair), Centre);
    public static readonly ToolCursor BrushTip = new(CursorGlyph.Icon(IconKind.Brush), new(3, 21));
    public static readonly ToolCursor PencilTip = new(CursorGlyph.Icon(IconKind.Pencil), new(2, 22));
    public static readonly ToolCursor EraserTip = new(CursorGlyph.Icon(IconKind.Eraser), new(5, 19));
    public static readonly ToolCursor CloneTip = new(CursorGlyph.Painted(EditorGlyphs.CloneStamp), new(12, 21));
    public static readonly ToolCursor HealTip = new(CursorGlyph.Painted(EditorGlyphs.Healing), Centre);

    /// <summary>Every description a tool can return, for the contact sheet.</summary>
    public static IReadOnlyList<ToolCursor> All { get; } = BuildAll();

    public static ToolCursor ForSelection(ToolCursor cursor, SelectionCombineMode mode) =>
        mode switch
        {
            SelectionCombineMode.Add => cursor.WithBadge(IconKind.Plus),
            SelectionCombineMode.Subtract => cursor.WithBadge(IconKind.Minus),
            SelectionCombineMode.Intersect => cursor.WithBadge(IconKind.X),
            _ => cursor,
        };

    /// <summary>The glyph a painting tool shows while its tip outline is too small to draw (spec §4).</summary>
    public static ToolCursor TipFor(ToolId id) =>
        id switch
        {
            ToolId.Brush => BrushTip,
            ToolId.Pencil => PencilTip,
            ToolId.Eraser => EraserTip,
            ToolId.Clone => CloneTip,
            ToolId.HealingBrush or ToolId.SpotHeal => HealTip,
            _ => Cross,
        };

    private static ToolCursor[] BuildAll()
    {
        ToolCursor[] plain =
        [
            Cross,
            Move,
            MoveDuplicate,
            Lasso,
            PolygonLasso,
            Wand,
            Crop,
            PaintBucket,
            Eyedropper,
            Hand,
            HandGrab,
            ZoomIn,
            ZoomOut,
            SourcePick,
            BrushTip,
            PencilTip,
            EraserTip,
            CloneTip,
            HealTip,
        ];
        ToolCursor[] selection = [Cross, Lasso, PolygonLasso, Wand];
        SelectionCombineMode[] modes = [SelectionCombineMode.Add, SelectionCombineMode.Subtract, SelectionCombineMode.Intersect];
        return [.. plain, .. selection.SelectMany(cursor => modes.Select(mode => ForSelection(cursor, mode)))];
    }
}
