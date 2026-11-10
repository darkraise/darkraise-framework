using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The one table of what each <see cref="EditorFeatures"/> flag owns: which tools, commands and panels it turns
/// on. Every tool and command has an entry, and the baseline's answer true for any feature set. Nothing else in
/// the editor decides whether a tool, command or panel exists.
/// </summary>
internal static class EditorFeatureMap
{
    public static bool AnySelection(EditorFeatures features) =>
        features.HasFlag(EditorFeatures.Marquee)
        || features.HasFlag(EditorFeatures.Lasso)
        || features.HasFlag(EditorFeatures.MagicWand)
        || features.HasFlag(EditorFeatures.QuickMask);

    public static bool AnyPainting(EditorFeatures features) => (features & EditorFeatures.Painting) != EditorFeatures.None;

    /// <summary>Any tool the bracket keys resize.</summary>
    public static bool AnyBrush(EditorFeatures features) =>
        features.HasFlag(EditorFeatures.Brush)
        || features.HasFlag(EditorFeatures.Pencil)
        || features.HasFlag(EditorFeatures.Eraser)
        || features.HasFlag(EditorFeatures.CloneStamp)
        || features.HasFlag(EditorFeatures.HealingBrush)
        || features.HasFlag(EditorFeatures.SpotHealing);

    public static bool AnyTransform(EditorFeatures features) =>
        features.HasFlag(EditorFeatures.FreeTransform) || features.HasFlag(EditorFeatures.DistortPerspective);

    public static bool NeedsInpaint(EditorFeatures features) =>
        features.HasFlag(EditorFeatures.ContentAwareFill) || features.HasFlag(EditorFeatures.SpotHealing);

    public static bool IsEnabled(ToolId tool, EditorFeatures features) =>
        tool switch
        {
            ToolId.Move or ToolId.Crop or ToolId.Hand or ToolId.Zoom => true,
            ToolId.MarqueeRect or ToolId.MarqueeRoundedRect or ToolId.MarqueeEllipse => features.HasFlag(EditorFeatures.Marquee),
            ToolId.Lasso or ToolId.PolygonLasso => features.HasFlag(EditorFeatures.Lasso),
            ToolId.Wand => features.HasFlag(EditorFeatures.MagicWand),
            ToolId.Brush => features.HasFlag(EditorFeatures.Brush),
            ToolId.Pencil => features.HasFlag(EditorFeatures.Pencil),
            ToolId.Eraser => features.HasFlag(EditorFeatures.Eraser),
            ToolId.Clone => features.HasFlag(EditorFeatures.CloneStamp),
            ToolId.SpotHeal => features.HasFlag(EditorFeatures.SpotHealing),
            ToolId.HealingBrush => features.HasFlag(EditorFeatures.HealingBrush),
            ToolId.Type => features.HasFlag(EditorFeatures.Text),
            ToolId.Gradient => features.HasFlag(EditorFeatures.Gradient),
            ToolId.PaintBucket => features.HasFlag(EditorFeatures.PaintBucket),
            ToolId.Eyedropper => features.HasFlag(EditorFeatures.Eyedropper),
            ToolId.Shapes => features.HasFlag(EditorFeatures.Shapes),
            ToolId.Slice => features.HasFlag(EditorFeatures.Slices),
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, "This tool has no feature entry."),
        };

    public static bool IsEnabled(CommandId command, EditorFeatures features) =>
        command switch
        {
            CommandId.ToolMove
            or CommandId.ToolCrop
            or CommandId.ToolHand
            or CommandId.ToolZoom
            or CommandId.TemporaryPan
            or CommandId.NewDocument
            or CommandId.Open
            or CommandId.Save
            or CommandId.SaveAs
            or CommandId.ExportAs
            or CommandId.CloseDocument
            or CommandId.Exit
            or CommandId.Undo
            or CommandId.Redo
            or CommandId.StepBackward
            or CommandId.RedoAlt
            or CommandId.Cut
            or CommandId.Copy
            or CommandId.CopyMerged
            or CommandId.Paste
            or CommandId.ImageSize
            or CommandId.CanvasSize
            or CommandId.RevealAll
            or CommandId.RotateCanvas90Cw
            or CommandId.RotateCanvas90Ccw
            or CommandId.RotateCanvas180
            or CommandId.RotateCanvasArbitrary
            or CommandId.FlipCanvasHorizontal
            or CommandId.FlipCanvasVertical
            or CommandId.ZoomFit
            or CommandId.ZoomActual
            or CommandId.ZoomIn
            or CommandId.ZoomOut
            or CommandId.ShowShortcutCheatSheet
            or CommandId.OpenLogFolder
            or CommandId.ShowAbout
            or CommandId.CommandSearch
            or CommandId.CycleScreenMode
            or CommandId.TogglePanels
            or CommandId.ApplyLayout1
            or CommandId.ApplyLayout2
            or CommandId.ApplyLayout3
            or CommandId.ApplyLayout4 => true,

            CommandId.ToolMarquee => features.HasFlag(EditorFeatures.Marquee),
            CommandId.ToolLasso => features.HasFlag(EditorFeatures.Lasso),
            CommandId.ToolWand => features.HasFlag(EditorFeatures.MagicWand),
            CommandId.ToolBrush => features.HasFlag(EditorFeatures.Brush) || features.HasFlag(EditorFeatures.Pencil),
            CommandId.ToolEraser => features.HasFlag(EditorFeatures.Eraser),
            CommandId.ToolClone => features.HasFlag(EditorFeatures.CloneStamp),
            CommandId.ToolSpotHeal => features.HasFlag(EditorFeatures.SpotHealing)
                || features.HasFlag(EditorFeatures.HealingBrush),
            CommandId.ToolType => features.HasFlag(EditorFeatures.Text),
            CommandId.ToolBucketGradient => features.HasFlag(EditorFeatures.Gradient)
                || features.HasFlag(EditorFeatures.PaintBucket),
            CommandId.ToolEyedropper => features.HasFlag(EditorFeatures.Eyedropper),
            CommandId.ToolShapes => features.HasFlag(EditorFeatures.Shapes),
            CommandId.ToolQuickMask => features.HasFlag(EditorFeatures.QuickMask),

            CommandId.SwapColors or CommandId.ResetColors => AnyPainting(features),
            CommandId.BrushSmaller or CommandId.BrushLarger => AnyBrush(features),
            CommandId.SelectAll
            or CommandId.Deselect
            or CommandId.ReselectLast
            or CommandId.InvertSelection
            or CommandId.FeatherSelection
            or CommandId.ExpandSelection
            or CommandId.ContractSelection
            or CommandId.BorderSelection
            or CommandId.SmoothSelection
            or CommandId.ToggleExtras
            or CommandId.Crop => AnySelection(features),

            CommandId.NewLayer
            or CommandId.DuplicateLayer
            or CommandId.DeleteLayer
            or CommandId.TogglePanelLayers
            or CommandId.TogglePanelHistogram => features.HasFlag(EditorFeatures.LayersPanel),
            CommandId.AddLayerMaskRevealAll
            or CommandId.AddLayerMaskHideAll
            or CommandId.DeleteLayerMask
            or CommandId.ApplyLayerMask
            or CommandId.ToggleLayerMaskEnabled
            or CommandId.ToggleLayerMaskLinked
            or CommandId.FocusLayerContent
            or CommandId.FocusLayerMask => features.HasFlag(EditorFeatures.LayerMasks),
            CommandId.AddLayerMaskFromSelection => features.HasFlag(EditorFeatures.LayerMasks) && AnySelection(features),
            CommandId.GroupLayers or CommandId.UngroupLayers => features.HasFlag(EditorFeatures.LayerGroups),
            CommandId.MergeDown or CommandId.MergeVisible or CommandId.Flatten or CommandId.Rasterize => features.HasFlag(
                EditorFeatures.LayerMerging
            ),
            CommandId.ClipToBelow => features.HasFlag(EditorFeatures.LayerClipping),
            CommandId.RotateLayer90Cw
            or CommandId.RotateLayer90Ccw
            or CommandId.RotateLayer180
            or CommandId.FlipLayerHorizontal
            or CommandId.FlipLayerVertical => features.HasFlag(EditorFeatures.LayerTransform),

            CommandId.Fill => features.HasFlag(EditorFeatures.Fill),
            CommandId.ContentAwareFill => features.HasFlag(EditorFeatures.ContentAwareFill),
            CommandId.TogglePanelColor => features.HasFlag(EditorFeatures.ColorPanel),
            CommandId.FreeTransform => features.HasFlag(EditorFeatures.FreeTransform),
            CommandId.Distort or CommandId.Perspective => features.HasFlag(EditorFeatures.DistortPerspective),
            CommandId.TogglePanelHistory => features.HasFlag(EditorFeatures.HistoryPanel),
            CommandId.ToggleRulers => features.HasFlag(EditorFeatures.Rulers),
            CommandId.ToggleGuides => features.HasFlag(EditorFeatures.Guides),
            CommandId.ToggleGrid => features.HasFlag(EditorFeatures.Grid),
            CommandId.ToggleSlices => features.HasFlag(EditorFeatures.Slices),
            CommandId.ToolSlice => features.HasFlag(EditorFeatures.Slices),
            CommandId.TogglePanelSlices => features.HasFlag(EditorFeatures.Slices),

            CommandId.NewAdjustmentCurves
            or CommandId.NewAdjustmentLevels
            or CommandId.NewAdjustmentHueSaturation
            or CommandId.NewAdjustmentBrightnessContrast
            or CommandId.NewAdjustmentExposure
            or CommandId.NewAdjustmentVibrance
            or CommandId.NewAdjustmentColorBalance
            or CommandId.NewAdjustmentBlackAndWhite
            or CommandId.NewAdjustmentInvert
            or CommandId.TogglePanelProperties
            or CommandId.TogglePanelAdjustments => features.HasFlag(EditorFeatures.AdjustmentLayers),

            CommandId.EnterDevelop
            or CommandId.ExitDevelop
            or CommandId.CommitDevelop
            or CommandId.ResetDevelop
            or CommandId.ToggleDevelopCompare
            or CommandId.ToggleDevelopCrop
            or CommandId.ToggleClippingOverlay => features.HasFlag(EditorFeatures.Develop),

            CommandId.Preferences => features.HasFlag(EditorFeatures.Preferences),

            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "This command has no feature entry."),
        };

    /// <summary>Whether the panel with one of <see cref="PanelRegionView"/>'s ids is in the column.</summary>
    public static bool IsPanelEnabled(string panelId, EditorFeatures features) =>
        panelId switch
        {
            PanelRegionView.DevelopPanelId => features.HasFlag(EditorFeatures.Develop),
            PanelRegionView.LayersPanelId or PanelRegionView.HistogramPanelId => features.HasFlag(EditorFeatures.LayersPanel),
            PanelRegionView.HistoryPanelId => features.HasFlag(EditorFeatures.HistoryPanel),
            PanelRegionView.SlicesPanelId => features.HasFlag(EditorFeatures.Slices),
            PanelRegionView.ColorPanelId => features.HasFlag(EditorFeatures.ColorPanel),
            PanelRegionView.PropertiesPanelId or PanelRegionView.AdjustmentsPanelId => features.HasFlag(
                EditorFeatures.AdjustmentLayers
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(panelId), panelId, "This is not a panel id."),
        };
}
