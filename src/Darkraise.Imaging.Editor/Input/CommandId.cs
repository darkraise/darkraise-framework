// src/Darkraise.Imaging.Editor/Input/CommandId.cs
namespace Darkraise.Imaging.Editor.Input;

/// <summary>
/// The M1 command surface (doc 12 §Shortcut manager, FR-UI-03). Every member has exactly one row in
/// <see cref="ShortcutTable.Defaults"/>; the M2 remap editor changes chords, never this enum.
/// </summary>
public enum CommandId
{
    // Tool selection — one per rail group (H2-09 binds each to a ToolGroup).
    ToolMove,
    ToolMarquee,
    ToolLasso,
    ToolWand,
    ToolCrop,
    ToolBrush,
    ToolEraser,
    ToolClone,
    ToolSpotHeal,
    ToolType,
    ToolBucketGradient,
    ToolEyedropper,
    ToolShapes,
    ToolQuickMask,
    ToolHand,
    ToolZoom,

    // Tool-adjacent
    SwapColors,
    ResetColors,
    BrushSmaller,
    BrushLarger,
    TemporaryPan,

    // File
    NewDocument,
    Open,
    Save,
    SaveAs,
    ExportAs,
    CloseDocument,
    Exit,

    // Edit / history
    Undo,
    Redo,
    StepBackward,
    RedoAlt,

    // Edit / clipboard
    Cut,
    Copy,
    CopyMerged,
    Paste,

    // Selection / transform
    Deselect,
    SelectAll,
    ReselectLast,
    InvertSelection,

    /// <summary>Edit ▸ Fill… (FR-SEL-01). New in v0.16, alongside the paint bucket.</summary>
    Fill,

    /// <summary>
    /// The context bar's Content-Aware Fill (spec §7.6): the Fill dialog's content-aware choice over the selection,
    /// without the dialog. An id of its own because the bar binds an id and <see cref="Fill"/> opens the dialog.
    /// </summary>
    ContentAwareFill,
    FreeTransform,

    /// <summary>Edit ▸ Distort (FR-XFRM-06): corners move independently.</summary>
    Distort,

    /// <summary>Edit ▸ Perspective (FR-XFRM-06): a corner pulls its neighbour symmetrically.</summary>
    Perspective,

    // Image
    ImageSize,
    CanvasSize,
    Crop,
    RevealAll,
    RotateCanvas90Cw,
    RotateCanvas90Ccw,
    RotateCanvas180,
    RotateCanvasArbitrary,
    FlipCanvasHorizontal,
    FlipCanvasVertical,

    /// <summary>
    /// Image ▸ Develop, and the tool options bar's Layers|Develop switcher (spec §1.4). A pair rather
    /// than one toggle id because a menu row and a segment each bind one id and neither can say "the
    /// other one": a single id would have to read the current view to decide what it does, which is
    /// exactly the state a segmented control is there to show rather than guess at.
    /// </summary>
    EnterDevelop,
    ExitDevelop,

    /// <summary>
    /// Edit in Editor (spec §4.5): the Develop panel's button and Image ▸ Edit in Editor, which bake the
    /// develop into the base layer as one undo step. A THIRD id rather than a second meaning for
    /// <see cref="ExitDevelop"/>, because the two leave the Develop view for opposite reasons — this one
    /// keeps what the session did, and <see cref="ExitDevelop"/> throws it away.
    /// </summary>
    CommitDevelop,

    /// <summary>Develop's Reset (v0.32, D82): every develop parameter back to its default, from the options bar.</summary>
    ResetDevelop,

    /// <summary>
    /// Before/after inside the Develop view, on backslash (spec §2.2, §4.4). ONE id that toggles, unlike
    /// the EnterDevelop/ExitDevelop pair above, because nothing shows compare as a two-state control the
    /// way the Layers|Develop switcher shows the view. The pair exists so a menu row and a switcher
    /// segment can each say which half they are; compare has no such surface, only the key.
    /// </summary>
    ToggleDevelopCompare,

    // View
    ZoomFit,
    ZoomActual,
    ZoomIn,
    ZoomOut,
    ToggleExtras,
    ToggleRulers,
    ToggleGuides,
    ToggleGrid,

    // Layer
    MergeDown,
    MergeVisible,

    // FR-DOC-15's other two operations, given ids in v0.13. Before that they had none at all, which is
    // a gap LiveMenuRowsCheck structurally cannot see: it catches a bound row with no handler, never a
    // capability that was never given a row.
    Flatten,
    Rasterize,
    DuplicateLayer,
    GroupLayers,
    UngroupLayers,
    NewLayer,
    DeleteLayer,
    ClipToBelow,

    // Layer ▸ Transform (FR-XFRM-04). Per-layer only — no arbitrary rotation here, that variant is
    // canvas-only (RotateCanvasArbitrary above).
    RotateLayer90Cw,
    RotateLayer90Ccw,
    RotateLayer180,
    FlipLayerHorizontal,
    FlipLayerVertical,

    // Layer ▸ New Adjustment Layer (FR-DOC-06). Nine ids rather than one parameterized id because
    // CommandDispatcher.Register takes no argument and a menu row binds an id.
    NewAdjustmentCurves,
    NewAdjustmentLevels,
    NewAdjustmentHueSaturation,
    NewAdjustmentBrightnessContrast,
    NewAdjustmentExposure,
    NewAdjustmentVibrance,
    NewAdjustmentColorBalance,
    NewAdjustmentBlackAndWhite,
    NewAdjustmentInvert,

    // Layer ▸ Layer Mask (FR-DOC-10). Separate ids per initial content rather than one parameterized id,
    // the same reasoning the nine NewAdjustment* ids carry: a menu row binds one id.
    AddLayerMaskRevealAll,
    AddLayerMaskHideAll,
    AddLayerMaskFromSelection,
    DeleteLayerMask,
    ApplyLayerMask,
    ToggleLayerMaskEnabled,
    ToggleLayerMaskLinked,

    // Held by the layers panel row rather than the menu, so the focus switch is reachable from the
    // keyboard as well as from a click.
    FocusLayerContent,
    FocusLayerMask,

    /// <summary>
    /// Edit ▸ Preferences… (FR-UI-12). New in v0.17, when the eleven page view-models that had been
    /// written since Stage 7 finally got a dialog. On Ctrl+K, Photoshop's own chord.
    /// </summary>
    Preferences,

    /// <summary>
    /// The command search (spec §8.1): a field over every command, tool and adjustment preset the workspace can run
    /// now. Global on Ctrl+F, and rebindable like any other id.
    /// </summary>
    CommandSearch,

    // Window / panels (H2-18 Window menu toggles)
    TogglePanelLayers,
    TogglePanelHistory,
    TogglePanelColor,
    TogglePanelProperties,
    TogglePanelAdjustments,

    /// <summary>F (spec §5.3): standard, panels as icons, canvas only, in turn.</summary>
    CycleScreenMode,

    /// <summary>
    /// Hides and restores the panels (spec §5.3). Tab reaches it through the canvas while the canvas has focus, not
    /// through the shortcut table, so Tab keeps moving focus everywhere else; the id is for a host's menu.
    /// </summary>
    TogglePanels,

    // Spec §5.4: the four built-in panel layouts, Painting, Retouch, Develop and Compact, on Alt+1 to Alt+4. Four ids
    // rather than one parameterized id for the reason the NewAdjustment* ids give: a menu row binds one id.
    ApplyLayout1,
    ApplyLayout2,
    ApplyLayout3,
    ApplyLayout4,

    // Help / diagnostics
    ShowShortcutCheatSheet,
    OpenLogFolder,
    ShowAbout,
    ToggleDevelopCrop,

    /// <summary>
    /// O in the Develop view (redesign spec §7.4): the clipping overlay on and off. Develop-scoped and
    /// text-suppressed, so an "o" typed into a preset name or a value field stays text.
    /// </summary>
    ToggleClippingOverlay,

    /// <summary>Window ▸ Histogram (spec §6.2): shows and hides the Histogram, Navigator and Info panel. No chord.</summary>
    TogglePanelHistogram,

    /// <summary>View ▸ Slices: shows and hides the slice outlines. No chord.</summary>
    ToggleSlices,

    /// <summary>K: selects the Slice tool.</summary>
    ToolSlice,

    /// <summary>Panels ▸ Slices: shows and hides the Slices panel. No chord.</summary>
    TogglePanelSlices,

    /// <summary>Select ▸ Modify ▸ Feather…, on Shift+F6.</summary>
    FeatherSelection,

    /// <summary>Select ▸ Modify ▸ Expand….</summary>
    ExpandSelection,

    /// <summary>Select ▸ Modify ▸ Contract….</summary>
    ContractSelection,

    /// <summary>Select ▸ Modify ▸ Border….</summary>
    BorderSelection,

    /// <summary>Select ▸ Modify ▸ Smooth….</summary>
    SmoothSelection,
}
