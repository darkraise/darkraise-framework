// src/Darkraise.Imaging.Editor/Input/ShortcutTable.cs
using System.Collections.Immutable;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Input;

/// <summary>Where a binding is live. TextEditSuppressed means "route to the focused text field instead".</summary>
[Flags]
public enum ShortcutScope : byte
{
    Global = 1,
    Canvas = 2,
    Develop = 4,
    TextEditSuppressed = 8,
}

public readonly record struct ShortcutBinding(KeyChord Chord, CommandId Command, ShortcutScope Scope, string? PsDeviation = null);

/// <summary>A default binding after the user override layer has been applied. Stage 8 reads .Binding.Chord.</summary>
public readonly record struct EffectiveShortcut(ShortcutBinding Binding, bool IsUserOverride);

public static class ShortcutTable
{
    private const ShortcutScope Tool = ShortcutScope.Canvas | ShortcutScope.TextEditSuppressed;
    private const ShortcutScope ToolInDevelop = Tool | ShortcutScope.Develop;

    private static ShortcutBinding K(string c, CommandId id, ShortcutScope s, string? dev = null) =>
        new(KeyChord.Parse(c), id, s, dev);

    public static ImmutableArray<ShortcutBinding> Defaults { get; } =
    [
        // Tool chords reach the hold rule in Develop, which runs the three tools Develop's rail shows and refuses the rest
        // out loud (spec §3.1); a scope drop there would refuse them in silence.
        K("V", CommandId.ToolMove, ToolInDevelop),
        K("M", CommandId.ToolMarquee, ToolInDevelop),
        K("L", CommandId.ToolLasso, ToolInDevelop),
        K("W", CommandId.ToolWand, ToolInDevelop),
        K("C", CommandId.ToolCrop, ToolInDevelop),
        K("B", CommandId.ToolBrush, ToolInDevelop),
        K("E", CommandId.ToolEraser, ToolInDevelop),
        K("S", CommandId.ToolClone, ToolInDevelop),
        K("J", CommandId.ToolSpotHeal, ToolInDevelop),
        K("T", CommandId.ToolType, ToolInDevelop),
        K("G", CommandId.ToolBucketGradient, ToolInDevelop),
        K("I", CommandId.ToolEyedropper, ToolInDevelop),
        K("U", CommandId.ToolShapes, ToolInDevelop),
        K("Q", CommandId.ToolQuickMask, ToolInDevelop),
        K("H", CommandId.ToolHand, ToolInDevelop),
        K("Z", CommandId.ToolZoom, ToolInDevelop),
        K("K", CommandId.ToolSlice, ToolInDevelop),
        K("X", CommandId.SwapColors, Tool),
        K("D", CommandId.ResetColors, Tool),
        K("[", CommandId.BrushSmaller, Tool),
        K("]", CommandId.BrushLarger, Tool),
        // Spec §5.3's screen modes. A view key, in the tool scope so it stands down while text is typed and in
        // Develop, where the panel column is the develop controls.
        K("F", CommandId.CycleScreenMode, Tool),
        // Navigation rather than an editor single-key, so it is the one member of the bare-letter
        // block that stays live in Develop -- doc 12's D30 paragraph names Space-pan beside
        // Ctrl+0/1/plus/minus as a chord the Develop view keeps.
        K("Space", CommandId.TemporaryPan, Tool | ShortcutScope.Develop),
        K("Ctrl+N", CommandId.NewDocument, ShortcutScope.Global),
        K("Ctrl+O", CommandId.Open, ShortcutScope.Global),
        K("Ctrl+S", CommandId.Save, ShortcutScope.Global),
        K("Ctrl+Shift+S", CommandId.SaveAs, ShortcutScope.Global),
        K("Ctrl+W", CommandId.CloseDocument, ShortcutScope.Global),
        K("Ctrl+Z", CommandId.Undo, ShortcutScope.Global),
        K("Ctrl+Shift+Z", CommandId.Redo, ShortcutScope.Global),
        K("Ctrl+Alt+Z", CommandId.StepBackward, ShortcutScope.Global),
        K("Ctrl+Y", CommandId.RedoAlt, ShortcutScope.Global, "Photoshop uses Ctrl+Y for proof colors"),
        K("Ctrl+X", CommandId.Cut, ShortcutScope.Global),
        K("Ctrl+C", CommandId.Copy, ShortcutScope.Global),
        K("Ctrl+Shift+C", CommandId.CopyMerged, ShortcutScope.Global),
        K("Ctrl+V", CommandId.Paste, ShortcutScope.Global),
        K("Ctrl+D", CommandId.Deselect, ShortcutScope.Global),
        K("Ctrl+A", CommandId.SelectAll, ShortcutScope.Global),
        K("Ctrl+Shift+D", CommandId.ReselectLast, ShortcutScope.Global),
        K("Ctrl+Shift+I", CommandId.InvertSelection, ShortcutScope.Global),
        K("Shift+F6", CommandId.FeatherSelection, ShortcutScope.Global),
        K("Ctrl+T", CommandId.FreeTransform, ShortcutScope.Canvas),
        K("\\", CommandId.ToggleDevelopCompare, ShortcutScope.Develop),
        K("R", CommandId.ToggleDevelopCrop, ShortcutScope.Develop),
        K("O", CommandId.ToggleClippingOverlay, ShortcutScope.Develop | ShortcutScope.TextEditSuppressed),
        K("Ctrl+0", CommandId.ZoomFit, ShortcutScope.Global),
        K("Ctrl+1", CommandId.ZoomActual, ShortcutScope.Global),
        K("Ctrl++", CommandId.ZoomIn, ShortcutScope.Global), // empty '+' segment == the plus key
        K("Ctrl+-", CommandId.ZoomOut, ShortcutScope.Global),
        K("Ctrl+H", CommandId.ToggleExtras, ShortcutScope.Global),
        K("Ctrl+K", CommandId.Preferences, ShortcutScope.Global),
        K("Ctrl+F", CommandId.CommandSearch, ShortcutScope.Global),
        K("Ctrl+;", CommandId.ToggleGuides, ShortcutScope.Global),
        K("Ctrl+'", CommandId.ToggleGrid, ShortcutScope.Global), // needs the H2-03 apostrophe mapping
        K("Ctrl+E", CommandId.MergeDown, ShortcutScope.Global),
        K("Ctrl+Shift+E", CommandId.MergeVisible, ShortcutScope.Global),
        K("Ctrl+J", CommandId.DuplicateLayer, ShortcutScope.Global),
        K("Ctrl+G", CommandId.GroupLayers, ShortcutScope.Global),
        K("Ctrl+Shift+G", CommandId.UngroupLayers, ShortcutScope.Global),
        K("Ctrl+Shift+N", CommandId.NewLayer, ShortcutScope.Global),
        // Spec §5.4's layouts. Global, so a layout can be put on screen from Develop too.
        K("Alt+1", CommandId.ApplyLayout1, ShortcutScope.Global),
        K("Alt+2", CommandId.ApplyLayout2, ShortcutScope.Global),
        K("Alt+3", CommandId.ApplyLayout3, ShortcutScope.Global),
        K("Alt+4", CommandId.ApplyLayout4, ShortcutScope.Global),
    ];
}
