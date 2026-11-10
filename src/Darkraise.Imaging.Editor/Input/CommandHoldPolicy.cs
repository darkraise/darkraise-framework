namespace Darkraise.Imaging.Editor.Input;

/// <summary>What holds a document right now: at most one of Develop, a live Free Transform or a text edit (spec §3.1).</summary>
public enum DocumentHold
{
    NoDocument,
    None,
    Develop,
    Transform,
    Text,
}

/// <summary>The rows of the hold table (spec §3.1). Every command belongs to exactly one.</summary>
public enum CommandClass
{
    View,
    File,
    Output,
    Develop,
    Session,
    Edit,
}

public enum HoldVerdict
{
    Allow,
    Refuse,
    Redirect,
}

/// <summary>The gate's answer for one command: run it, refuse it with a reason, or run another handler in its place.</summary>
public readonly record struct GateAnswer(HoldVerdict Verdict, string? Reason, Func<Task>? Redirect)
{
    public static GateAnswer Allow => new(HoldVerdict.Allow, null, null);

    public static GateAnswer Refuse(string reason) => new(HoldVerdict.Refuse, reason, null);

    public static GateAnswer RedirectTo(Func<Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return new(HoldVerdict.Redirect, null, handler);
    }
}

/// <summary>
/// The one table that decides what may act on a document while something holds it (spec §3.1). A command missing from
/// <see cref="ClassOf"/> throws rather than taking a default, so a new id fails its test until it is placed.
/// </summary>
public static class CommandHoldPolicy
{
    // The view rows that act on the canvas, which has nothing to show with no picture open.
    private static readonly HashSet<CommandId> CanvasViews =
    [
        CommandId.ZoomFit,
        CommandId.ZoomActual,
        CommandId.ZoomIn,
        CommandId.ZoomOut,
        CommandId.ToggleExtras,
        CommandId.TemporaryPan,
    ];

    // The three tools Develop's rail shows: C, H and Z.
    private static readonly HashSet<CommandId> DevelopRailTools = [CommandId.ToolCrop, CommandId.ToolHand, CommandId.ToolZoom];

    // Ctrl+A, C, X and V act on the text being typed.
    private static readonly HashSet<CommandId> TextRedirects =
    [
        CommandId.SelectAll,
        CommandId.Copy,
        CommandId.Cut,
        CommandId.Paste,
    ];

    public static CommandClass ClassOf(CommandId id) =>
        id switch
        {
            CommandId.ZoomFit
            or CommandId.ZoomActual
            or CommandId.ZoomIn
            or CommandId.ZoomOut
            or CommandId.ToggleExtras
            or CommandId.ToggleRulers
            or CommandId.ToggleGuides
            or CommandId.ToggleGrid
            or CommandId.ToggleSlices
            or CommandId.TemporaryPan
            or CommandId.SwapColors
            or CommandId.ResetColors
            or CommandId.BrushSmaller
            or CommandId.BrushLarger
            or CommandId.Preferences
            or CommandId.CommandSearch
            or CommandId.TogglePanelLayers
            or CommandId.TogglePanelHistory
            or CommandId.TogglePanelColor
            or CommandId.TogglePanelProperties
            or CommandId.TogglePanelAdjustments
            or CommandId.TogglePanelHistogram
            or CommandId.TogglePanelSlices
            or CommandId.CycleScreenMode
            or CommandId.TogglePanels
            or CommandId.ApplyLayout1
            or CommandId.ApplyLayout2
            or CommandId.ApplyLayout3
            or CommandId.ApplyLayout4
            or CommandId.ShowShortcutCheatSheet
            or CommandId.OpenLogFolder
            or CommandId.ShowAbout => CommandClass.View,
            CommandId.NewDocument or CommandId.Open or CommandId.CloseDocument or CommandId.Exit => CommandClass.File,
            CommandId.Save or CommandId.SaveAs or CommandId.ExportAs or CommandId.CopyMerged => CommandClass.Output,
            CommandId.EnterDevelop
            or CommandId.ExitDevelop
            or CommandId.CommitDevelop
            or CommandId.ResetDevelop
            or CommandId.ToggleDevelopCompare
            or CommandId.ToggleDevelopCrop
            or CommandId.ToggleClippingOverlay => CommandClass.Develop,
            CommandId.Undo or CommandId.Redo or CommandId.StepBackward or CommandId.RedoAlt => CommandClass.Session,
            CommandId.ToolMove
            or CommandId.ToolMarquee
            or CommandId.ToolLasso
            or CommandId.ToolWand
            or CommandId.ToolCrop
            or CommandId.ToolBrush
            or CommandId.ToolEraser
            or CommandId.ToolClone
            or CommandId.ToolSpotHeal
            or CommandId.ToolType
            or CommandId.ToolBucketGradient
            or CommandId.ToolEyedropper
            or CommandId.ToolShapes
            or CommandId.ToolQuickMask
            or CommandId.ToolHand
            or CommandId.ToolZoom
            or CommandId.ToolSlice
            or CommandId.Cut
            or CommandId.Copy
            or CommandId.Paste
            or CommandId.Deselect
            or CommandId.SelectAll
            or CommandId.ReselectLast
            or CommandId.InvertSelection
            or CommandId.FeatherSelection
            or CommandId.ExpandSelection
            or CommandId.ContractSelection
            or CommandId.BorderSelection
            or CommandId.SmoothSelection
            or CommandId.Fill
            or CommandId.ContentAwareFill
            or CommandId.FreeTransform
            or CommandId.Distort
            or CommandId.Perspective
            or CommandId.ImageSize
            or CommandId.CanvasSize
            or CommandId.Crop
            or CommandId.RevealAll
            or CommandId.RotateCanvas90Cw
            or CommandId.RotateCanvas90Ccw
            or CommandId.RotateCanvas180
            or CommandId.RotateCanvasArbitrary
            or CommandId.FlipCanvasHorizontal
            or CommandId.FlipCanvasVertical
            or CommandId.MergeDown
            or CommandId.MergeVisible
            or CommandId.Flatten
            or CommandId.Rasterize
            or CommandId.DuplicateLayer
            or CommandId.GroupLayers
            or CommandId.UngroupLayers
            or CommandId.NewLayer
            or CommandId.DeleteLayer
            or CommandId.ClipToBelow
            or CommandId.RotateLayer90Cw
            or CommandId.RotateLayer90Ccw
            or CommandId.RotateLayer180
            or CommandId.FlipLayerHorizontal
            or CommandId.FlipLayerVertical
            or CommandId.NewAdjustmentCurves
            or CommandId.NewAdjustmentLevels
            or CommandId.NewAdjustmentHueSaturation
            or CommandId.NewAdjustmentBrightnessContrast
            or CommandId.NewAdjustmentExposure
            or CommandId.NewAdjustmentVibrance
            or CommandId.NewAdjustmentColorBalance
            or CommandId.NewAdjustmentBlackAndWhite
            or CommandId.NewAdjustmentInvert
            or CommandId.AddLayerMaskRevealAll
            or CommandId.AddLayerMaskHideAll
            or CommandId.AddLayerMaskFromSelection
            or CommandId.DeleteLayerMask
            or CommandId.ApplyLayerMask
            or CommandId.ToggleLayerMaskEnabled
            or CommandId.ToggleLayerMaskLinked
            or CommandId.FocusLayerContent
            or CommandId.FocusLayerMask => CommandClass.Edit,
            _ => throw new ArgumentOutOfRangeException(
                nameof(id),
                id,
                "This command has no class in the hold table; give it one."
            ),
        };

    public static HoldVerdict Verdict(CommandId id, DocumentHold hold)
    {
        var cls = ClassOf(id);
        return hold switch
        {
            DocumentHold.NoDocument => cls switch
            {
                CommandClass.View => RefusedWhen(CanvasViews.Contains(id)),
                CommandClass.File => RefusedWhen(id == CommandId.CloseDocument),
                _ => HoldVerdict.Refuse,
            },
            DocumentHold.None => RefusedWhen(cls == CommandClass.Develop && id != CommandId.EnterDevelop),
            DocumentHold.Develop => RefusedWhen(cls == CommandClass.Edit && !DevelopRailTools.Contains(id)),
            DocumentHold.Transform => cls switch
            {
                CommandClass.View or CommandClass.File => HoldVerdict.Allow,
                CommandClass.Develop => RefusedWhen(id != CommandId.EnterDevelop),
                // They switch the live transform between its affine and quad modes, so refusing them would
                // leave the Edit ▸ Transform rows unable to do the one thing they exist for.
                CommandClass.Edit when id is CommandId.Distort or CommandId.Perspective => HoldVerdict.Allow,
                _ => HoldVerdict.Refuse,
            },
            DocumentHold.Text => cls switch
            {
                CommandClass.View or CommandClass.File => HoldVerdict.Allow,
                CommandClass.Output => RefusedWhen(id != CommandId.Save),
                CommandClass.Develop => RefusedWhen(id != CommandId.EnterDevelop),
                CommandClass.Edit when TextRedirects.Contains(id) => HoldVerdict.Redirect,
                _ => HoldVerdict.Refuse,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(hold), hold, null),
        };
    }

    public static string? HoldReason(DocumentHold hold) =>
        hold switch
        {
            DocumentHold.Transform => "while transforming",
            DocumentHold.Develop => "in Develop",
            DocumentHold.Text => "while typing",
            DocumentHold.NoDocument => "with no picture open",
            _ => null,
        };

    private static HoldVerdict RefusedWhen(bool refused) => refused ? HoldVerdict.Refuse : HoldVerdict.Allow;
}
