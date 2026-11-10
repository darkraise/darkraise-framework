using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// What each feature flag owns, written out from the feature spec's tables rather than read from the map under
/// test.
/// </summary>
internal static class FeatureExpectations
{
    /// <summary>The thirty-four flags in bit order: a flag's own bit is its index here.</summary>
    public static readonly EditorFeatures[] Flags =
    [
        EditorFeatures.LayersPanel,
        EditorFeatures.LayerMasks,
        EditorFeatures.LayerGroups,
        EditorFeatures.LayerMerging,
        EditorFeatures.LayerClipping,
        EditorFeatures.LayerTransform,
        EditorFeatures.Brush,
        EditorFeatures.Pencil,
        EditorFeatures.Eraser,
        EditorFeatures.PaintBucket,
        EditorFeatures.Gradient,
        EditorFeatures.Eyedropper,
        EditorFeatures.Fill,
        EditorFeatures.ColorPanel,
        EditorFeatures.Marquee,
        EditorFeatures.Lasso,
        EditorFeatures.MagicWand,
        EditorFeatures.QuickMask,
        EditorFeatures.CloneStamp,
        EditorFeatures.SpotHealing,
        EditorFeatures.HealingBrush,
        EditorFeatures.ContentAwareFill,
        EditorFeatures.Text,
        EditorFeatures.Shapes,
        EditorFeatures.FreeTransform,
        EditorFeatures.DistortPerspective,
        EditorFeatures.HistoryPanel,
        EditorFeatures.Rulers,
        EditorFeatures.Guides,
        EditorFeatures.Grid,
        EditorFeatures.AdjustmentLayers,
        EditorFeatures.Develop,
        EditorFeatures.Preferences,
        EditorFeatures.Slices,
    ];

    public static readonly ToolId[] BaselineTools = [ToolId.Move, ToolId.Crop, ToolId.Hand, ToolId.Zoom];

    public static readonly CommandId[] BaselineCommands =
    [
        CommandId.ToolMove,
        CommandId.ToolCrop,
        CommandId.ToolHand,
        CommandId.ToolZoom,
        CommandId.TemporaryPan,
        CommandId.NewDocument,
        CommandId.Open,
        CommandId.Save,
        CommandId.SaveAs,
        CommandId.ExportAs,
        CommandId.CloseDocument,
        CommandId.Exit,
        CommandId.Undo,
        CommandId.Redo,
        CommandId.StepBackward,
        CommandId.RedoAlt,
        CommandId.Cut,
        CommandId.Copy,
        CommandId.CopyMerged,
        CommandId.Paste,
        CommandId.ImageSize,
        CommandId.CanvasSize,
        CommandId.RevealAll,
        CommandId.RotateCanvas90Cw,
        CommandId.RotateCanvas90Ccw,
        CommandId.RotateCanvas180,
        CommandId.RotateCanvasArbitrary,
        CommandId.FlipCanvasHorizontal,
        CommandId.FlipCanvasVertical,
        CommandId.ZoomFit,
        CommandId.ZoomActual,
        CommandId.ZoomIn,
        CommandId.ZoomOut,
        CommandId.ShowShortcutCheatSheet,
        CommandId.OpenLogFolder,
        CommandId.ShowAbout,
        CommandId.CommandSearch,
        CommandId.CycleScreenMode,
        CommandId.TogglePanels,
        CommandId.ApplyLayout1,
        CommandId.ApplyLayout2,
        CommandId.ApplyLayout3,
        CommandId.ApplyLayout4,
    ];

    // In the enum and the map, registered by no workspace: the host registers Preferences, and nothing
    // registers the two focus ids.
    private static readonly CommandId[] NeverRegistered =
    [
        CommandId.Preferences,
        CommandId.FocusLayerContent,
        CommandId.FocusLayerMask,
    ];

    public static EditorFeatures OwnBit(EditorFeatures flag) => (EditorFeatures)(1L << Array.IndexOf(Flags, flag));

    /// <summary>Everything except <paramref name="flag"/>'s own bit, which also turns off each flag that carries it.</summary>
    public static EditorFeatures Without(EditorFeatures flag) => EditorFeatures.All & ~OwnBit(flag);

    public static EditorFeatures WithoutAny(params EditorFeatures[] flags)
    {
        var result = EditorFeatures.All;
        foreach (var flag in flags)
            result &= ~OwnBit(flag);
        return result;
    }

    public static TheoryData<EditorFeatures> EveryFlag()
    {
        var data = new TheoryData<EditorFeatures>();
        foreach (var flag in Flags)
            data.Add(flag);
        return data;
    }

    public static ToolId[] ToolsOf(EditorFeatures flag) =>
        flag switch
        {
            EditorFeatures.Brush => [ToolId.Brush],
            EditorFeatures.Pencil => [ToolId.Pencil],
            EditorFeatures.Eraser => [ToolId.Eraser],
            EditorFeatures.PaintBucket => [ToolId.PaintBucket],
            EditorFeatures.Gradient => [ToolId.Gradient],
            EditorFeatures.Eyedropper => [ToolId.Eyedropper],
            EditorFeatures.Marquee => [ToolId.MarqueeRect, ToolId.MarqueeEllipse],
            EditorFeatures.Lasso => [ToolId.Lasso, ToolId.PolygonLasso],
            EditorFeatures.MagicWand => [ToolId.Wand],
            EditorFeatures.CloneStamp => [ToolId.Clone],
            EditorFeatures.SpotHealing => [ToolId.SpotHeal],
            EditorFeatures.HealingBrush => [ToolId.HealingBrush],
            EditorFeatures.Text => [ToolId.Type],
            EditorFeatures.Shapes => [ToolId.Shapes],
            EditorFeatures.Slices => [ToolId.Slice],
            _ => [],
        };

    /// <summary>
    /// The commands <paramref name="flag"/> alone turns on and its absence turns off. A command two flags share
    /// (the B, G and J rail chords, the selection and colour commands) is in <see cref="SharedPieces"/> instead.
    /// </summary>
    public static CommandId[] CommandsOf(EditorFeatures flag) =>
        flag switch
        {
            EditorFeatures.LayersPanel =>
            [
                CommandId.NewLayer,
                CommandId.DuplicateLayer,
                CommandId.DeleteLayer,
                CommandId.TogglePanelLayers,
                CommandId.TogglePanelHistogram,
            ],
            EditorFeatures.LayerMasks =>
            [
                CommandId.AddLayerMaskRevealAll,
                CommandId.AddLayerMaskHideAll,
                CommandId.DeleteLayerMask,
                CommandId.ApplyLayerMask,
                CommandId.ToggleLayerMaskEnabled,
                CommandId.ToggleLayerMaskLinked,
                CommandId.FocusLayerContent,
                CommandId.FocusLayerMask,
            ],
            EditorFeatures.LayerGroups => [CommandId.GroupLayers, CommandId.UngroupLayers],
            EditorFeatures.LayerMerging => [CommandId.MergeDown, CommandId.MergeVisible, CommandId.Flatten, CommandId.Rasterize],
            EditorFeatures.LayerClipping => [CommandId.ClipToBelow],
            EditorFeatures.LayerTransform =>
            [
                CommandId.RotateLayer90Cw,
                CommandId.RotateLayer90Ccw,
                CommandId.RotateLayer180,
                CommandId.FlipLayerHorizontal,
                CommandId.FlipLayerVertical,
            ],
            EditorFeatures.Eraser => [CommandId.ToolEraser],
            EditorFeatures.Eyedropper => [CommandId.ToolEyedropper],
            EditorFeatures.Fill => [CommandId.Fill],
            EditorFeatures.ContentAwareFill => [CommandId.ContentAwareFill],
            EditorFeatures.ColorPanel => [CommandId.TogglePanelColor],
            EditorFeatures.Marquee => [CommandId.ToolMarquee],
            EditorFeatures.Lasso => [CommandId.ToolLasso],
            EditorFeatures.MagicWand => [CommandId.ToolWand],
            EditorFeatures.QuickMask => [CommandId.ToolQuickMask],
            EditorFeatures.CloneStamp => [CommandId.ToolClone],
            EditorFeatures.Text => [CommandId.ToolType],
            EditorFeatures.Shapes => [CommandId.ToolShapes],
            EditorFeatures.FreeTransform => [CommandId.FreeTransform],
            EditorFeatures.DistortPerspective => [CommandId.Distort, CommandId.Perspective],
            EditorFeatures.HistoryPanel => [CommandId.TogglePanelHistory],
            EditorFeatures.Rulers => [CommandId.ToggleRulers],
            EditorFeatures.Guides => [CommandId.ToggleGuides],
            EditorFeatures.Grid => [CommandId.ToggleGrid],
            EditorFeatures.Slices => [CommandId.ToggleSlices, CommandId.ToolSlice, CommandId.TogglePanelSlices],
            EditorFeatures.AdjustmentLayers =>
            [
                CommandId.NewAdjustmentCurves,
                CommandId.NewAdjustmentLevels,
                CommandId.NewAdjustmentHueSaturation,
                CommandId.NewAdjustmentBrightnessContrast,
                CommandId.NewAdjustmentExposure,
                CommandId.NewAdjustmentVibrance,
                CommandId.NewAdjustmentColorBalance,
                CommandId.NewAdjustmentBlackAndWhite,
                CommandId.NewAdjustmentInvert,
                CommandId.TogglePanelProperties,
                CommandId.TogglePanelAdjustments,
            ],
            EditorFeatures.Develop =>
            [
                CommandId.EnterDevelop,
                CommandId.ExitDevelop,
                CommandId.CommitDevelop,
                CommandId.ResetDevelop,
                CommandId.ToggleDevelopCompare,
                CommandId.ToggleDevelopCrop,
                CommandId.ToggleClippingOverlay,
            ],
            EditorFeatures.Preferences => [CommandId.Preferences],
            _ => [],
        };

    /// <summary><see cref="CommandsOf"/> less the ids no workspace registers.</summary>
    public static CommandId[] RegisteredCommandsOf(EditorFeatures flag) => [.. CommandsOf(flag).Except(NeverRegistered)];

    public static string[] PanelsOf(EditorFeatures flag) =>
        flag switch
        {
            EditorFeatures.LayersPanel => [PanelRegionView.LayersPanelId, PanelRegionView.HistogramPanelId],
            EditorFeatures.HistoryPanel => [PanelRegionView.HistoryPanelId],
            EditorFeatures.ColorPanel => [PanelRegionView.ColorPanelId],
            EditorFeatures.AdjustmentLayers => [PanelRegionView.PropertiesPanelId, PanelRegionView.AdjustmentsPanelId],
            EditorFeatures.Develop => [PanelRegionView.DevelopPanelId],
            EditorFeatures.Slices => [PanelRegionView.SlicesPanelId],
            _ => [],
        };

    /// <summary>
    /// The commands several flags share: the command, the least that turns it on, and everything else with the
    /// flags that turn it on removed.
    /// </summary>
    public static TheoryData<CommandId, EditorFeatures, EditorFeatures> SharedPieces()
    {
        var noSelection = WithoutAny(
            EditorFeatures.Marquee,
            EditorFeatures.Lasso,
            EditorFeatures.MagicWand,
            EditorFeatures.QuickMask
        );
        var noPainting = WithoutAny(
            EditorFeatures.Brush,
            EditorFeatures.Pencil,
            EditorFeatures.Eraser,
            EditorFeatures.PaintBucket,
            EditorFeatures.Gradient,
            EditorFeatures.Eyedropper,
            EditorFeatures.Fill,
            EditorFeatures.ColorPanel
        );
        var noBrushTool = WithoutAny(
            EditorFeatures.Brush,
            EditorFeatures.Pencil,
            EditorFeatures.Eraser,
            EditorFeatures.CloneStamp,
            EditorFeatures.HealingBrush,
            EditorFeatures.SpotHealing
        );
        return new TheoryData<CommandId, EditorFeatures, EditorFeatures>
        {
            { CommandId.SwapColors, EditorFeatures.ColorPanel, noPainting },
            { CommandId.ResetColors, EditorFeatures.Eyedropper, noPainting },
            { CommandId.BrushSmaller, EditorFeatures.SpotHealing, noBrushTool },
            { CommandId.BrushLarger, EditorFeatures.Eraser, noBrushTool },
            { CommandId.SelectAll, EditorFeatures.MagicWand, noSelection },
            { CommandId.Deselect, EditorFeatures.Lasso, noSelection },
            { CommandId.ReselectLast, EditorFeatures.Marquee, noSelection },
            { CommandId.InvertSelection, EditorFeatures.QuickMask, noSelection },
            { CommandId.FeatherSelection, EditorFeatures.Marquee, noSelection },
            { CommandId.ExpandSelection, EditorFeatures.Lasso, noSelection },
            { CommandId.ContractSelection, EditorFeatures.MagicWand, noSelection },
            { CommandId.BorderSelection, EditorFeatures.QuickMask, noSelection },
            { CommandId.SmoothSelection, EditorFeatures.Marquee, noSelection },
            { CommandId.ToggleExtras, EditorFeatures.Marquee, noSelection },
            { CommandId.Crop, EditorFeatures.Lasso, noSelection },
            { CommandId.AddLayerMaskFromSelection, EditorFeatures.LayerMasks | EditorFeatures.Marquee, noSelection },
            {
                CommandId.AddLayerMaskFromSelection,
                EditorFeatures.LayerMasks | EditorFeatures.Lasso,
                Without(EditorFeatures.LayerMasks)
            },
            { CommandId.ToolBrush, EditorFeatures.Pencil, WithoutAny(EditorFeatures.Brush, EditorFeatures.Pencil) },
            {
                CommandId.ToolBucketGradient,
                EditorFeatures.PaintBucket,
                WithoutAny(EditorFeatures.Gradient, EditorFeatures.PaintBucket)
            },
            {
                CommandId.ToolSpotHeal,
                EditorFeatures.HealingBrush,
                WithoutAny(EditorFeatures.SpotHealing, EditorFeatures.HealingBrush)
            },
        };
    }
}
