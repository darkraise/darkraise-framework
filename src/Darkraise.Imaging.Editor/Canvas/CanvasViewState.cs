using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// Immutable canvas view transform (FR-UI-01). Every derived quantity is recomputed from
/// (<see cref="Scale"/>, <see cref="DocumentOrigin"/>) on demand rather than accumulated, so repeated
/// zooming cannot drift. All screen coordinates here are PHYSICAL pixels: the framework hands controls
/// logical DIPs, and the canvas control multiplies by the window DPI scale before anything reaches
/// this type (doc 12 §Canvas view math).
/// </summary>
public sealed class CanvasViewState(double scale, PointD documentOrigin)
{
    public double Scale { get; } = Math.Clamp(scale, ZoomLadder.MinScale, ZoomLadder.MaxScale);

    /// <summary>The document-space point drawn at physical (0,0) of the canvas surface.</summary>
    public PointD DocumentOrigin { get; } = documentOrigin;

    public PointD ScreenToDocument(PointD physicalPx) =>
        new(DocumentOrigin.X + physicalPx.X / Scale, DocumentOrigin.Y + physicalPx.Y / Scale);

    public PointD DocumentToScreen(PointD documentPx) =>
        new((documentPx.X - DocumentOrigin.X) * Scale, (documentPx.Y - DocumentOrigin.Y) * Scale);

    /// <summary>
    /// Ctrl+wheel: <paramref name="direction"/> signed ladder rungs — a count, not just a sign, so a
    /// wheel event carrying several notches moves several rungs. Re-anchored so the document pixel
    /// under the cursor stays put.
    /// </summary>
    public CanvasViewState WithZoomAtCursor(int direction, PointD screenPhysical) =>
        WithScaleAtCursor(ZoomLadder.Step(Scale, direction), screenPhysical);

    /// <summary>
    /// Ctrl+0 (fit) and Ctrl+1 (100%) set an absolute scale instead of stepping, so they need this
    /// entry point; <see cref="WithZoomAtCursor"/> is its one-rung special case.
    /// </summary>
    public CanvasViewState WithScaleAtCursor(double scale, PointD screenPhysical)
    {
        var clamped = Math.Clamp(scale, ZoomLadder.MinScale, ZoomLadder.MaxScale);
        var anchor = ScreenToDocument(screenPhysical);
        return new CanvasViewState(
            clamped,
            new PointD(anchor.X - screenPhysical.X / clamped, anchor.Y - screenPhysical.Y / clamped)
        );
    }

    /// <summary>Pans by a physical-pixel drag delta: dragging the content right moves the origin left.</summary>
    public CanvasViewState WithPan(PointD deltaPhysical) =>
        new(
            Scale,
            new PointD(
                DocumentOrigin.X - deltaPhysical.X / Scale,
                DocumentOrigin.Y - deltaPhysical.Y / Scale
            )
        );

    /// <summary>
    /// Doc 12's stale-but-instant pan: the physical-pixel offset at which a bitmap whose contents were
    /// rendered under <paramref name="rendered"/> should be drawn while this view is in force, so a drag
    /// tracks the cursor instead of waiting for the engine's next frame. Null when the scales differ —
    /// doc 12 asks for translation only, and scaling a stale bitmap would show the picture at a size it
    /// was never rendered at.
    /// </summary>
    public PointD? TranslationFrom(CanvasViewState rendered)
    {
        // Relative rather than absolute: scales span 0.1 to 32, so a fixed epsilon that suits one rail
        // is meaningless at the other.
        if (Math.Abs(rendered.Scale - Scale) > Scale * ScaleMatchTolerance)
            return null;

        return new PointD(
            (rendered.DocumentOrigin.X - DocumentOrigin.X) * Scale,
            (rendered.DocumentOrigin.Y - DocumentOrigin.Y) * Scale
        );
    }

    /// <summary>
    /// Relative tolerance for "the same scale". Scale arrives from ladder arithmetic and through
    /// Math.Clamp, so exact equality would drop the offset for a view that never zoomed and make the pan
    /// stutter for a frame at unpredictable moments.
    /// </summary>
    private const double ScaleMatchTolerance = 1e-9;

    /// <summary>
    /// The viewport request for a canvas surface of <paramref name="outputPhysicalPx"/>. At or below
    /// 100% the engine is asked for the screen resolution and picks its own pyramid level; above 100%
    /// it renders the visible document pixels 1:1 and the retained bitmap is drawn scaled up
    /// (doc 12 §Canvas view math). Rejects a zero-area surface: the caller must not issue a viewport
    /// update while its control is laid out at zero size.
    /// </summary>
    public ViewportSpec ToViewportSpec(SizeI outputPhysicalPx, MonitorProfileId monitor)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputPhysicalPx.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputPhysicalPx.Height);

        var visible = new RectD(
            DocumentOrigin.X,
            DocumentOrigin.Y,
            outputPhysicalPx.Width / Scale,
            outputPhysicalPx.Height / Scale
        );
        var output =
            Scale <= 1.0
                ? outputPhysicalPx
                : new SizeI((int)Math.Ceiling(visible.Width), (int)Math.Ceiling(visible.Height));
        return new ViewportSpec(visible, Scale <= 1.0 ? Scale : 1.0, output, monitor);
    }
}
