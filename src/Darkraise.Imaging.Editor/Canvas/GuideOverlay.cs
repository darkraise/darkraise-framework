using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>What a finished guide drag asks the document to do.</summary>
public enum GuideDropAction
{
    /// <summary>Nothing: a guide pulled out of a band and put straight back was never created.</summary>
    None,
    Add,
    Move,
    Delete,
}

/// <summary>One finished guide drag, resolved into the single command it becomes.</summary>
public readonly record struct GuideDrop(GuideDropAction Action, Guide Guide);

/// <summary>
/// The canvas's guide layer (FR-UI-09): which guides exist, which one is being dragged, and what a
/// release means.
///
/// <para>Both drag sources feed this one object. A press inside a ruler band pulls a NEW guide out; a
/// press on an existing guide moves it; a release back over the band deletes it. They differ only in
/// where the gesture started, so they share one session rather than each keeping their own — two
/// half-implementations of the same gesture is how a guide ends up movable but not deletable.</para>
///
/// <para>Positions arrive as canvas-local PHYSICAL pixels, the space
/// <see cref="CanvasPointerEvent.Physical"/> already works in, so a drag driven from the canvas and one
/// driven from a ruler are expressed identically. That is also what makes "the pointer is back over the
/// band" a coordinate rather than a flag somebody has to remember to pass: it is a negative coordinate
/// on the guide's own axis.</para>
/// </summary>
public sealed class GuideOverlay
{
    /// <summary>
    /// How near a guide a press has to land to grab it, in SCREEN pixels — converted to document units
    /// per gesture, so the grab feels the same at 12% and at 800%. The same reasoning
    /// <c>FreeTransformController.GrabRadiusScreenPx</c> gives for its handles.
    /// </summary>
    public const double GrabRadiusScreenPx = 5.0;

    private Guide? _drag;
    private bool _dragIsNew;

    /// <summary>The document's committed guides. Default empty, which is a canvas with no document.</summary>
    public Func<ImmutableArray<Guide>> Source { get; set; } = () => [];

    /// <summary>The View menu's Guides row. A hidden guide is neither painted nor grabbable.</summary>
    public Func<bool> Visible { get; set; } = () => true;

    /// <summary>
    /// Where a finished drag goes — one <c>DocumentCommand</c>, and so exactly one history entry. Null
    /// makes the layer read-only, which is what a canvas with no document should be.
    /// </summary>
    public Func<GuideDrop, Task>? Commit { get; set; }

    /// <summary>Repaint request. A guide drag changes nothing the frame pipeline republishes.</summary>
    public Action? Invalidate { get; set; }

    /// <summary>The guide under the pointer right now, or null when no drag is live.</summary>
    public Guide? Dragging => _drag;

    /// <summary>
    /// The command the last finished drag issued, so a caller can await what a pointer-up started.
    /// <c>CanvasControl</c> cannot await it — a mouse-up handler returns void — and without a handle a
    /// test would assert on the document before the engine had touched it. Mirrors
    /// <c>MarqueeToolController.LastOperation</c>.
    /// </summary>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    public bool IsDragging => _drag is not null;

    /// <summary>
    /// What the canvas paints: the committed guides with the live drag folded in at its current
    /// position. A new guide is appended and a moved one replaced, so the picture shows where the guide
    /// WILL be rather than where it still is — which is the whole point of previewing a drag.
    /// </summary>
    public ImmutableArray<Guide> ForPaint()
    {
        var guides = Source();
        if (_drag is not { } live)
            return guides;
        return guides.RemoveAll(g => g.Id == live.Id).Add(live);
    }

    /// <summary>
    /// Pulls a new guide out of a band. The orientation is PERPENDICULAR to the ruler it came from: the
    /// top band measures across and yields a horizontal guide, whose position is a Y coordinate.
    /// </summary>
    public void BeginFromRuler(
        GuideOrientation orientation,
        PointD canvasPhysical,
        CanvasViewState view
    )
    {
        ArgumentNullException.ThrowIfNull(view);
        _dragIsNew = true;
        _drag = new Guide(
            NextId(Source()),
            orientation,
            PositionOf(orientation, canvasPhysical, view)
        );
        Invalidate?.Invoke();
    }

    /// <summary>
    /// Grabs the guide under a press on the canvas, if there is one. False leaves the press to whatever
    /// would otherwise have had it — a tool, or a pan — so an ordinary click is unaffected.
    /// </summary>
    public bool BeginOnCanvas(PointD canvasPhysical, CanvasViewState view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (IsDragging || !Visible() || view.Scale <= 0)
            return false;

        var document = view.ScreenToDocument(canvasPhysical);
        double tolerance = GrabRadiusScreenPx / view.Scale;
        Guide? best = null;
        double bestDistance = double.PositiveInfinity;
        foreach (var guide in Source())
        {
            double at = guide.Orientation == GuideOrientation.Horizontal ? document.Y : document.X;
            double distance = Math.Abs(at - guide.Position);
            if (distance <= tolerance && distance < bestDistance)
            {
                bestDistance = distance;
                best = guide;
            }
        }

        if (best is null)
            return false;
        _dragIsNew = false;
        _drag = best;
        Invalidate?.Invoke();
        return true;
    }

    public void Update(PointD canvasPhysical, CanvasViewState view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (_drag is not { } live)
            return;
        _drag = live with { Position = PositionOf(live.Orientation, canvasPhysical, view) };
        Invalidate?.Invoke();
    }

    /// <summary>
    /// Releases the drag and issues its one command. A release back over the band the guide belongs to
    /// deletes an existing guide and discards a new one — the same gesture in both directions, which is
    /// how a person removes a guide without hunting for a menu row.
    /// </summary>
    public Task EndAsync(PointD canvasPhysical, CanvasViewState view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (_drag is not { } live)
            return Task.CompletedTask;

        bool overRuler =
            live.Orientation == GuideOrientation.Horizontal
                ? canvasPhysical.Y < 0
                : canvasPhysical.X < 0;
        var dropped = live with { Position = PositionOf(live.Orientation, canvasPhysical, view) };
        bool wasNew = _dragIsNew;
        _drag = null;
        _dragIsNew = false;
        Invalidate?.Invoke();

        var action = (wasNew, overRuler) switch
        {
            (true, false) => GuideDropAction.Add,
            (true, true) => GuideDropAction.None,
            (false, false) => GuideDropAction.Move,
            (false, true) => GuideDropAction.Delete,
        };
        if (action == GuideDropAction.None || Commit is null)
            return LastOperation = Task.CompletedTask;
        return LastOperation = Commit(new GuideDrop(action, dropped));
    }

    /// <summary>
    /// Abandons a live drag without committing. Called when the ground the gesture stood on is gone —
    /// the active document changed — for the reason <c>CanvasControl.ResetInput</c> gives: a latch left
    /// armed carries onto whatever document arrives next.
    /// </summary>
    public void Cancel()
    {
        if (_drag is null)
            return;
        _drag = null;
        _dragIsNew = false;
        Invalidate?.Invoke();
    }

    private static double PositionOf(
        GuideOrientation orientation,
        PointD canvasPhysical,
        CanvasViewState view
    )
    {
        var document = view.ScreenToDocument(canvasPhysical);
        return orientation == GuideOrientation.Horizontal ? document.Y : document.X;
    }

    /// <summary>
    /// One past the highest id in use. <c>AddGuideCommand</c> takes a fully-formed <c>Guide</c>, so the
    /// caller allocates — and reusing an id would make <c>MoveGuideCommand</c> move the wrong line.
    /// </summary>
    public static GuideId NextId(ImmutableArray<Guide> guides)
    {
        uint next = 1;
        foreach (var guide in guides)
            if (guide.Id.Value >= next)
                next = guide.Id.Value + 1;
        return new GuideId(next);
    }
}
