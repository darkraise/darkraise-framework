namespace Darkraise.Imaging.Editor;

/// <summary>
/// What an editor session offers beyond its baseline (the canvas, the Move, Crop, Hand and Zoom tools, undo, the
/// clipboard, the Image menu's size, rotate and flip commands, zoom and export): one flag per tool, panel and
/// capability (slice outlines among them), with group names as unions. A flag is on when every one of its bits is set
/// (<c>features.HasFlag(flag)</c>), so a flag that depends on another carries that flag's bit.
/// </summary>
[Flags]
public enum EditorFeatures : long
{
    None = 0,

    // Layers
    LayersPanel = 1L << 0,
    LayerMasks = 1L << 1 | LayersPanel,
    LayerGroups = 1L << 2 | LayersPanel,
    LayerMerging = 1L << 3 | LayersPanel,
    LayerClipping = 1L << 4 | LayersPanel,
    LayerTransform = 1L << 5 | LayersPanel,

    // Painting
    Brush = 1L << 6,
    Pencil = 1L << 7,
    Eraser = 1L << 8,
    PaintBucket = 1L << 9,
    Gradient = 1L << 10,
    Eyedropper = 1L << 11,
    Fill = 1L << 12,
    ColorPanel = 1L << 13,

    // Selections
    Marquee = 1L << 14,
    Lasso = 1L << 15,
    MagicWand = 1L << 16,
    QuickMask = 1L << 17 | Brush,

    // Retouching
    CloneStamp = 1L << 18,
    SpotHealing = 1L << 19,
    HealingBrush = 1L << 20,
    ContentAwareFill = 1L << 21 | Fill,

    Text = 1L << 22,
    Shapes = 1L << 23,

    // Transform
    FreeTransform = 1L << 24,
    DistortPerspective = 1L << 25,

    HistoryPanel = 1L << 26,

    // Guides
    Rulers = 1L << 27,
    Guides = 1L << 28 | Rulers,
    Grid = 1L << 29,

    AdjustmentLayers = 1L << 30 | LayersPanel,
    Develop = 1L << 31,
    Preferences = 1L << 32,

    // Slices
    Slices = 1L << 33,

    // Shorthand unions
    Layers = LayersPanel | LayerMasks | LayerGroups | LayerMerging | LayerClipping | LayerTransform,
    Painting = Brush | Pencil | Eraser | PaintBucket | Gradient | Eyedropper | Fill | ColorPanel,
    Selections = Marquee | Lasso | MagicWand | QuickMask,
    Retouching = CloneStamp | SpotHealing | HealingBrush | ContentAwareFill,
    Transform = FreeTransform | DistortPerspective,
    GuidesAndGrid = Rulers | Guides | Grid,
    All =
        Layers
        | Painting
        | Selections
        | Retouching
        | Text
        | Shapes
        | Transform
        | HistoryPanel
        | GuidesAndGrid
        | AdjustmentLayers
        | Develop
        | Preferences
        | Slices,
}
