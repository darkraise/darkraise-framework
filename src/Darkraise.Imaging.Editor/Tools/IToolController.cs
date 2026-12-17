using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

public enum ToolId
{
    Move,
    MarqueeRect,

    /// <summary>The marquee group's middle variant: a rectangle with rounded corners of a chosen radius.</summary>
    MarqueeRoundedRect,
    MarqueeEllipse,
    Lasso,
    PolygonLasso,
    Wand,
    Crop,
    Brush,

    /// <summary>
    /// Hard-edged, no anti-aliasing (FR-TOOL-02). A variant of the brush group rather than a slot of
    /// its own, which is where Photoshop puts it and what the rail's <c>Variants</c> mechanism is for.
    /// </summary>
    Pencil,
    Eraser,
    Clone,
    SpotHeal,

    /// <summary>
    /// FR-TOOL-09. The second variant of Spot Healing's J group, Photoshop's pairing, so it costs no chord.
    /// </summary>
    HealingBrush,
    Type,

    /// <summary>
    /// FR-TOOL-06's two tools, paired on the G chord the way Photoshop pairs them and the way the brush
    /// and pencil already share B. They were one enum member until v0.16, when the slot stopped being a
    /// placeholder and the two turned out to need entirely different options.
    /// </summary>
    Gradient,
    PaintBucket,
    Eyedropper,
    Shapes,
    Hand,
    Zoom,

    /// <summary>Draws, selects, moves and resizes the document's slices (named regions).</summary>
    Slice,
}

/// <summary>
/// One rail slot. Variants[0] is the primary; Key is the bare chord that selects the group and, on a
/// repeat press, advances within it. Command is the CommandId H2-07 bound to that same chord.
/// </summary>
public sealed record ToolGroup(ToolId Primary, ImmutableArray<ToolId> Variants, string Key, CommandId Command);

/// <summary>
/// What every controller is handed on activation. It carries no engine type: per the H2-01 port canon
/// a signature must never mention Document, which app tests cannot construct. The document seam is
/// the app-owned <see cref="GetPaint"/> port; both it and <see cref="GetTargetLayer"/> return null
/// when no document is active — the welcome view is up, or the active document changed mid-gesture.
/// </summary>
/// <param name="GetView">Reads the canvas's current view state.</param>
/// <param name="SetView">Replaces the canvas's view state.</param>
/// <param name="Colors">The foreground and background colours shared by every painting tool.</param>
/// <param name="GetPaint">The paint seam for the active document, or null when none is active.</param>
/// <param name="GetTargetLayer">The layer a gesture writes to, or null when none is active.</param>
/// <param name="GetSelection">
/// The selection seam, added in v0.6 beside <see cref="GetPaint"/>. Optional with a null-returning
/// default so the many existing constructions — every brush, eyedropper and rail test — keep
/// compiling and keep meaning "no selection port here", which is exactly true of them.
/// </param>
/// <param name="GetTransform">The move and free-transform seam, added in v0.6 beside <see cref="GetSelection"/>.</param>
/// <param name="GetText">
/// The on-canvas text-editing seam, added in v0.12 beside <see cref="GetTransform"/>. Optional with
/// a null default so every ToolContext construction that predates the type tool keeps compiling and
/// keeps meaning "no such port here", which is exactly true of them.
/// </param>
/// <param name="GetPaintTarget">
/// Which surface a stroke should write, resolved from the layers panel's focus and from the active
/// layer's kind. Optional with a null default so every ToolContext construction that predates masks
/// keeps compiling and keeps meaning "paint the pixels", which is exactly true of them.
/// </param>
/// <param name="GetEdit">
/// The document-command seam, for tools that issue a DocumentCommand directly rather than through a
/// gesture port — the crop tool's CropCommand is the first. Optional with a null default so every
/// ToolContext construction that predates it keeps compiling and keeps meaning "no such port here",
/// which is exactly true of them.
/// </param>
/// <param name="GetCanvasSize">
/// The active document's canvas size, for a tool that needs the whole canvas rather than a layer or
/// a selection — the crop tool's initial rect (the whole canvas, at activation) is the first.
/// Optional with a null-returning default so every ToolContext construction that predates it keeps
/// compiling and keeps meaning "no document open", which is exactly true of them.
/// </param>
/// <param name="SelectLayer">
/// Replaces the layers panel's selection with exactly one layer — the Move tool's auto-select seam
/// (FR-XFRM-09). Optional with a null default so every ToolContext construction that predates it
/// keeps compiling and keeps meaning "no such callback here", which is exactly true of them.
/// </param>
/// <param name="Invalidate">
/// Repaints the canvas for a state change <see cref="Canvas.CanvasControl"/> has no other way to
/// learn about. A pointer move already invalidates through <see cref="IToolController.PaintsOverlay"/>
/// (<c>CanvasControl.Apply</c>'s own gate), and a document mutation invalidates when its resulting
/// frame lands (<c>CanvasControl.ApplyFrame</c>) — but a key press or an options-bar control can
/// change what <see cref="IToolController.PaintOverlay"/> would draw without either of those ever
/// firing, and nothing else was watching. The crop tool's Escape (abandoning a rect) and its preset
/// re-fit (an options-bar combo box) are the first two callers. Optional with a null default so
/// every ToolContext construction that predates it keeps compiling and keeps meaning "nothing needs
/// telling", which held for every tool before those two.
/// </param>
/// <param name="GetShapes">
/// The shape create/edit seam, added in v0.14 beside <see cref="GetText"/>. Optional with a null
/// default so every ToolContext construction that predates the Shapes tool keeps compiling and
/// keeps meaning "no such port here", which is exactly true of them.
/// </param>
/// <param name="Snap">
/// Puts a document point onto the nearest guide, grid line or canvas edge within tolerance, or
/// returns it unchanged (FR-UI-09). Added in v0.15 beside <see cref="GetShapes"/>, optional with a
/// null default so every ToolContext construction that predates snapping keeps compiling and keeps
/// meaning "nothing snaps here", which is exactly true of them.
///
/// <para><b>Offering it is not the same as using it.</b> Only the shape create drag and the Move
/// tool call this; a brush stroke deliberately does not, because snapping each dab of a continuous
/// path would drag the line onto the nearest guide and fight the hand holding it. The rule for a
/// future gesture is whether it has ONE point that means something — a corner, a translation — or a
/// stream of points that only mean something together. See <c>SnapPolicy</c>.</para>
/// </param>
/// <param name="GetGradient">
/// The gradient drag's seam (FR-TOOL-06), added in v0.16 beside <see cref="GetShapes"/>. Optional
/// with a null default so every ToolContext construction that predates the gradient tool keeps
/// compiling and keeps meaning "no such port here", which is exactly true of them.
/// </param>
/// <param name="HealSpot">
/// Queues a spot heal on the active document (FR-TOOL-08), added in v0.31 beside
/// <see cref="GetGradient"/>. The task completes with whether the heal landed, once it has run or
/// been dropped, which is when the tool stops drawing its overlay. Optional with a null default so
/// every ToolContext construction that predates spot heal keeps compiling and keeps meaning "no
/// such seam here", which is exactly true of them.
/// </param>
/// <param name="SelectNextAddedLayers">
/// Arms the layers panel to select the next layers to appear (v0.32, B7): the type tool calls it
/// when it commits a new text layer, which arrives only after the commit returns. Optional with a
/// null default so every ToolContext construction that predates it keeps meaning "no panel here".
/// </param>
/// <param name="IsQuickMask">
/// Whether the active document is in Quick Mask (FR-SEL-08), where the brush, pencil and eraser paint the
/// selection instead of a layer. Optional with a null default so every construction that predates Quick
/// Mask keeps meaning "never in Quick Mask", which is exactly true of them.
/// </param>
/// <param name="GetLengthUnits">
/// The ruler unit and the active document's PPI, which a readout reads lengths in (spec §7.7). Optional with a
/// null default so every construction that predates readouts keeps compiling and reads in pixels.
/// </param>
/// <param name="GetSlices">
/// The active document's slices, in list order. Optional with a null default: null means no slice port, so the
/// Slice tool has nothing to hit and selects nothing.
/// </param>
/// <param name="GetSliceSelection">
/// The workspace's selected slices. Optional with a null default: null means no slice port, so the Slice tool
/// selects nothing and nudges nothing.
/// </param>
/// <param name="SetSliceSelection">
/// Replaces the workspace's slice selection. Optional with a null default: null means no slice port, so a click
/// with the Slice tool selects nothing.
/// </param>
/// <param name="RequestSliceRename">
/// Asks for a name for a slice the Slice tool just drew. Optional with a null default: null means no slice port,
/// so a drawn slice keeps its numbered name.
/// </param>
/// <param name="GetReadOnlyReason">
/// Why the active document cannot be edited, or null when it can. Read by a tool that works on a read-only document
/// but must still refuse its editing gestures. Optional with a null default: null means always editable.
/// </param>
/// <param name="ForgetNextAddedLayers">
/// Disarms <see cref="SelectNextAddedLayers"/> when the commit it was armed for fails, so the rows the next
/// unrelated change brings in are not selected instead. Optional with a null default, as every member above.
/// </param>
public sealed record ToolContext(
    Func<CanvasViewState> GetView,
    Action<CanvasViewState> SetView,
    ToolColorState Colors,
    Func<IDocumentPaintPort?> GetPaint,
    Func<LayerId?> GetTargetLayer,
    Func<IDocumentSelectionPort?>? GetSelection = null,
    Func<IDocumentTransformPort?>? GetTransform = null,
    Func<IDocumentTextPort?>? GetText = null,
    Func<PaintTargetKind>? GetPaintTarget = null,
    Func<ILayerEditPort?>? GetEdit = null,
    Func<SizeI?>? GetCanvasSize = null,
    Action<LayerId>? SelectLayer = null,
    Action? Invalidate = null,
    Func<IDocumentShapePort?>? GetShapes = null,
    Func<PointD, PointD>? Snap = null,
    Func<IDocumentGradientPort?>? GetGradient = null,
    Func<SpotHealRequest, Task<bool>>? HealSpot = null,
    Action? SelectNextAddedLayers = null,
    Func<bool>? IsQuickMask = null,
    Func<LengthUnits>? GetLengthUnits = null,
    Func<ImmutableArray<Slice>>? GetSlices = null,
    Func<ImmutableHashSet<SliceId>>? GetSliceSelection = null,
    Action<ImmutableHashSet<SliceId>>? SetSliceSelection = null,
    Action<SliceId>? RequestSliceRename = null,
    Func<string?>? GetReadOnlyReason = null,
    Action? ForgetNextAddedLayers = null
);

public interface IToolController
{
    ToolId Id { get; }

    /// <summary>Custom cursor, or null to use <see cref="SystemCursor"/>. Maps to Control.CustomCursor (Control.cs:687).</summary>
    CustomCursor? Cursor { get; }

    /// <summary>Stock cursor used when <see cref="Cursor"/> is null. Maps to Control.Cursor (Control.cs:684).</summary>
    CursorType SystemCursor { get; }

    /// <summary>
    /// The cursor this tool shows now (spec §4), or null to fall back to <see cref="Cursor"/> and
    /// <see cref="SystemCursor"/>. <paramref name="modifiers"/> are the keys held now; while a gesture is in
    /// progress a modifier-dependent cursor is the one the gesture latched at press instead, so the badge never
    /// promises what the drag in hand will not do. Default null, so an implementer outside this assembly keeps
    /// compiling.
    /// </summary>
    ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => null;

    /// <summary>Options strip for this tool, or null for tools with no options (Hand, Zoom).</summary>
    ToolOptionsViewModel? Options { get; }

    void Activate(ToolContext context);

    /// <summary>
    /// The tool is being switched away from. A controller settles whatever it has open here — for
    /// almost all of them that means cancelling, which is why <see cref="AbandonGesture"/> defaults to
    /// calling this.
    /// </summary>
    void Deactivate();

    /// <summary>
    /// Throw away whatever is open, because the ground it stood on is gone: the active document
    /// changed, or the window is closing. Defaults to <see cref="Deactivate"/>, which is exactly right
    /// for every controller whose deactivation already discards.
    ///
    /// <para>It is a separate seam for the one controller where the two differ. The type tool COMMITS
    /// an inked session on a tool switch — the text stays on the picture — but must discard it here,
    /// because the session is pinned to a revision of the outgoing document and committing it into
    /// whichever document is now in front would put the words somewhere nobody typed them.</para>
    /// </summary>
    void AbandonGesture() => Deactivate();
    void PointerDown(in CanvasPointerEvent e);
    void PointerMove(in CanvasPointerEvent e);
    void PointerUp(in CanvasPointerEvent e);

    /// <summary>
    /// The press in hand ended without a release: the mouse capture was taken away (another window came to the front)
    /// or the focus moved to another control. <paramref name="e"/> is where the pointer was last seen, with the button
    /// and the modifiers the drag had there; no <see cref="PointerUp"/> follows.
    ///
    /// <para>Defaults to <see cref="PointerUp"/>: what a drag has done is already on the picture, so it is kept as the
    /// one undo step its release would have made, rather than left open for the next press to throw away. A tool whose
    /// release is a click, or opens something that needs the keyboard, drops the press instead.</para>
    /// </summary>
    void PointerInterrupted(in CanvasPointerEvent e) => PointerUp(in e);

    /// <summary>
    /// The pointer left the canvas surface. Default no-op; only tools that track hover state (the
    /// brush outline) need to react.
    /// </summary>
    void PointerLeave() { }

    bool HandleKey(in KeyChord chord);

    /// <summary>
    /// A character was typed while the canvas had focus (Win32 <c>WM_CHAR</c>, via
    /// <c>Control.OnChar</c>). Default no-op: only the type tool wants text.
    ///
    /// <para>Separate from <see cref="HandleKey"/> because the two carry different things.
    /// <c>WM_KEYDOWN</c> carries a virtual-key code, which names a key POSITION — the key at VK 'A'
    /// types "q" on a French layout — while <c>WM_CHAR</c> carries the character the active keyboard
    /// layout and any dead-key sequence actually resolved to. Text has to come from the second.</para>
    ///
    /// <para><see cref="Canvas.CanvasControl"/> drops control characters before this is called, so an
    /// implementation may insert whatever it is handed. Backspace, Delete and the arrows arrive
    /// through <see cref="HandleKey"/> as the key codes they are.</para>
    /// </summary>
    void HandleChar(char c) { }

    /// <summary>
    /// Whether this tool is currently consuming typed characters, so a bare-letter tool chord
    /// must reach it rather than the rail. Default false.
    ///
    /// <para>Without this the type tool cannot type: <c>Window.PreviewKeyDown</c> runs ahead of
    /// focus routing, so "b" would select the brush AND have its WM_CHAR swallowed by
    /// <c>CharSwallowLatch</c>. Eighteen of the twenty-six letters are tool chords, so this is
    /// the difference between the tool working and not working at all.</para>
    /// </summary>
    bool ConsumesTypedCharacters => false;

    /// <summary>Whether this tool still takes input on a read-only document; a tool that only views or reads returns true.</summary>
    bool WorksOnReadOnlyDocument => false;

    /// <summary>
    /// Whether <see cref="PaintOverlay"/> can currently put anything on screen. Default false, so
    /// <see cref="Canvas.CanvasControl"/> can gate its per-pointer-move repaint on this instead of
    /// invalidating for every tool on every move — a canvas with no tool, or one with no overlay (Move,
    /// Hand, Zoom), must not start repainting per motion event.
    /// </summary>
    bool PaintsOverlay => false;

    /// <summary>
    /// What the current drag is doing, for the plate the canvas draws beside the cursor (spec §7.7), or null
    /// when there is nothing to say. Read on every paint, so an implementation computes it from live state.
    /// </summary>
    CanvasReadout? Readout => null;

    /// <summary>
    /// Whether this tool wants the FX-06 continuous frame tick — an animation of its own, as
    /// distinct from the marching ants, which <see cref="Canvas.CanvasControl"/> already drives
    /// from the selection. Default false, so a document with nothing animating does not repaint at
    /// the scheduler's cadence. The type tool's blinking caret is the first and only asker.
    /// </summary>
    bool WantsFrameTicks => false;

    /// <summary>
    /// One tick, delivered only while <see cref="WantsFrameTicks"/> holds. A tool that changes
    /// what its overlay would draw here must ask for the repaint itself, through
    /// <see cref="ToolContext.Invalidate"/>: the canvas cannot see a change inside a controller.
    /// </summary>
    void OnFrameTick(float deltaMs) { }

    /// <summary>
    /// What the next press or drag does with <paramref name="modifiers"/> held, for the status line (redesign
    /// spec §5.5). Default empty: a tool with nothing to say leaves the hint blank, and an implementer outside
    /// this assembly keeps compiling.
    /// </summary>
    string HintFor(KeyModifiers modifiers) => "";

    /// <summary>
    /// Tool chrome drawn after the ants in CanvasControl.OnPaintForeground, in DIPs — the same unit
    /// <paramref name="dc"/> draws everything else in. <paramref name="dpiScale"/> is
    /// Window.DpiScale, handed down because <see cref="CanvasViewState"/> works in physical device
    /// pixels (its own doc comment) and has no DPI of its own to convert with.
    /// </summary>
    void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale);
}
