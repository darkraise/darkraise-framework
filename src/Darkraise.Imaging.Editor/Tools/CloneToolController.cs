using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// FR-TOOL-07's clone stamp and FR-TOOL-09's healing brush: Alt-click pins a source, dragging clones from it.
///
/// <para>
/// <b>Why the gesture owns a <see cref="CloneOptions"/> rather than building one per stroke.</b> The
/// engine's aligned mode caches its resolved offset ON the options object, and
/// <c>CloneOptions</c>'s own comment explains why it had to: one <c>IInteractiveSession</c> is one
/// stroke, so a per-stroke applier cannot carry state between strokes. It asks the app to treat one
/// <c>CloneOptions</c> as one clone gesture — created at the Alt-click, handed unchanged to every
/// stroke until the next Alt-click. Rebuilding it per stroke would leave aligned mode resetting its
/// offset every time, which looks correct stroke by stroke and is wrong across them.
/// </para>
/// </summary>
public sealed class CloneToolController(
    ToolId id,
    CloneOptionsViewModel options,
    Action<string>? report = null,
    BrushToolKind kind = BrushToolKind.CloneStamp
) : IToolController
{
    internal const string NoSource = "Alt-click to set a source point first.";

    /// <summary>Marker size in DIPs, matching the brush outline's own minimum so the two read as one family.</summary>
    private const double MarkerArmPx = 6.0;

    /// <summary>The engine tool this controller drives: the clone stamp or the healing brush, which share
    /// every part of the gesture and differ only in what the engine does at commit.</summary>
    public BrushToolKind Kind { get; } =
        kind is BrushToolKind.CloneStamp or BrushToolKind.HealingBrush
            ? kind
            : throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only source tools.");

    private ToolContext? _context;
    private IStrokeHandle? _stroke;
    private Task? _pendingCommit;

    /// <summary>The live gesture: null until the first Alt-click, replaced by every later one.</summary>
    private CloneOptions? _gesture;

    /// <summary>
    /// This gesture's offset once a stroke has resolved one, mirroring
    /// <c>CloneApplier.ResolveOffset</c>: <c>SourcePoint − firstDab</c>, cached across strokes when
    /// aligned and re-derived per stroke when not. Held here only so the marker can point where the
    /// engine is actually sampling — the engine keeps its own copy and neither reads the other's, so
    /// this must not drift from the rule above.
    /// </summary>
    private PointD? _alignedOffset;
    private PointD? _strokeOffset;

    private PointD _hover;

    public PointD? HoverPoint { get; private set; }

    public ToolId Id => id;

    public CursorType SystemCursor => CursorType.Cross;

    public CustomCursor? Cursor => null;

    public ToolOptionsViewModel? Options => options;

    public bool PaintsOverlay => true;

    public void PointerLeave() => HoverPoint = null;

    public bool IsTipClamped(CanvasViewState view, double dpiScale) =>
        options.Size / 2.0 * view.Scale / dpiScale < BrushToolController.MinOutlineRadiusPx;

    /// <summary>The tip outline in DIPs, as <c>BrushToolController.OutlineFor</c> computes its own.</summary>
    public (PointD Center, double RadiusPx)? OutlineFor(CanvasViewState view, double dpiScale)
    {
        if (HoverPoint is not { } point)
            return null;
        var physical = view.DocumentToScreen(point);
        var center = new PointD(physical.X / dpiScale, physical.Y / dpiScale);
        var radius = Math.Max(options.Size / 2.0 * view.Scale / dpiScale, BrushToolController.MinOutlineRadiusPx);
        return (center, radius);
    }

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale)
    {
        if (_stroke is null && (modifiers & KeyModifiers.Alt) != 0)
            return ToolCursors.SourcePick;
        return IsTipClamped(view, dpiScale) ? ToolCursors.TipFor(id) : ToolCursors.Cross;
    }

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate()
    {
        CancelStroke();
        _strokeOffset = null;
        _context = null;
        HoverPoint = null;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;

        // Alt-click pins and draws nothing. Checked before the stroke path so a pin can be re-set
        // mid-retouch without first releasing whatever the tool was doing.
        if ((e.Modifiers & KeyModifiers.Alt) != 0)
        {
            PinSource(e.Document);
            return;
        }

        if (_gesture is null)
        {
            report?.Invoke(NoSource);
            return;
        }

        // The same guard BrushToolController carries, for the same reason its own comment gives: a
        // stroke begun while the previous one is still committing would take the still-volatile
        // preview revision as its baseline and be discarded whole, with no error.
        if (_pendingCommit is { IsCompleted: false })
        {
            report?.Invoke("Finishing the previous stroke.");
            return;
        }
        _pendingCommit = null;
        if (_stroke is not null)
            return;

        if (_context.GetPaint() is not { } paint || _context.GetTargetLayer() is not { } target)
            return;

        var start = paint.BeginStroke(
            new StrokeSpec
            {
                Tool = Kind,
                Brush = options.ToBrushParameters(),
                TargetLayer = target,
                CloneOptions = _gesture,
            }
        );
        if (start.RefusalReason is { } refusal)
        {
            report?.Invoke(refusal);
            return;
        }

        _stroke = start.Handle;
        // Resolved here, from this stroke's first point, exactly as the engine will resolve it from
        // this stroke's first dab.
        var derived = new PointD(_gesture.SourcePoint.X - e.Document.X, _gesture.SourcePoint.Y - e.Document.Y);
        _strokeOffset = options.Aligned ? (_alignedOffset ??= derived) : derived;
        _hover = e.Document;
        _stroke?.Extend(e.Document);
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        _hover = e.Document;
        HoverPoint = e.Document;
        _stroke?.Extend(e.Document);
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        _hover = e.Document;
        HoverPoint = e.Document;
        if (_stroke is not { } stroke)
            return;
        stroke.Extend(e.Document);
        _stroke = null;
        // Non-aligned re-derives from its own first dab every stroke, so the offset must not survive
        // this one; aligned keeps it, which is the whole of "keeps the source offset across strokes".
        if (!options.Aligned)
            _strokeOffset = null;
        _pendingCommit = CommitAsync(stroke);
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (chord is { KeyCode: 0x1B, Ctrl: false, Shift: false, Alt: false } && _stroke is not null)
        {
            CancelStroke();
            // The engine resolved this stroke's offset from its first dab before the cancel returned,
            // so the rule PointerUp applies holds here too.
            if (!options.Aligned)
                _strokeOffset = null;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Where the engine is sampling from, in document space, or null before anything is pinned.
    ///
    /// <para>
    /// Kept separate from <see cref="PaintOverlay"/> so the rule can be asserted without a drawing
    /// context, the way <c>BrushToolController.OutlineFor</c> is. On the pin itself until an offset
    /// exists; tracking the pointer by that offset once one does.
    /// </para>
    /// </summary>
    public PointD? SourceMarkerFor(CanvasViewState view, double dpiScale)
    {
        if (_gesture is null)
            return null;
        if (_strokeOffset is not { } offset)
            return _gesture.SourcePoint;
        return new PointD(_hover.X + offset.X, _hover.Y + offset.Y);
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(dc);
        var ink = new Color(255, 255, 255);
        if (!IsTipClamped(view, dpiScale) && OutlineFor(view, dpiScale) is { } outline)
            dc.DrawEllipse(
                (float)(outline.Center.X - outline.RadiusPx),
                (float)(outline.Center.Y - outline.RadiusPx),
                (float)(outline.RadiusPx * 2),
                (float)(outline.RadiusPx * 2),
                ink,
                1f
            );
        if (SourceMarkerFor(view, dpiScale) is not { } source)
            return;

        // DocumentToScreen answers in PHYSICAL device pixels and IDrawingContext draws in DIPs, so the
        // centre is divided here — the same conversion, and the same reason, as the brush outline's.
        var physical = view.DocumentToScreen(source);
        float cx = (float)(physical.X / dpiScale);
        float cy = (float)(physical.Y / dpiScale);
        dc.DrawLine(cx - (float)MarkerArmPx, cy, cx + (float)MarkerArmPx, cy, ink, 1f);
        dc.DrawLine(cx, cy - (float)MarkerArmPx, cx, cy + (float)MarkerArmPx, ink, 1f);
    }

    // A commit alone releases nothing: the baseline pin, the preview surface's tiles and the stroke's
    // private source compositor are freed only by Dispose, faulted commit or not.
    private static async Task CommitAsync(IStrokeHandle stroke)
    {
        try
        {
            await stroke.CommitAsync();
        }
        finally
        {
            stroke.Dispose();
        }
    }

    private void CancelStroke()
    {
        var stroke = _stroke;
        _stroke = null;
        stroke?.Cancel();
        stroke?.Dispose();
    }

    private void PinSource(PointD at)
    {
        // A NEW instance every time, never a mutation of the old one: the engine's aligned cache lives
        // on this object and has no reset, so a fresh gesture must be a fresh object.
        _gesture = new CloneOptions(
            at,
            // Null is how the engine asks for the composite (CloneApplier falls back to
            // CloneSourceReader.FromComposite), which is what "sample all layers" means.
            options.SampleAllLayers
                ? null
                : _context?.GetTargetLayer(),
            options.Aligned,
            options.SampleAllLayers
        );
        _alignedOffset = null;
        _strokeOffset = null;
    }
}
