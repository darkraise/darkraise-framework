using System.Globalization;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Canvas;

public enum RulerOrientation : byte
{
    Horizontal,
    Vertical,
}

/// <summary>Where a guide drag out of a band has got to.</summary>
public enum RulerDragPhase : byte
{
    Begin,
    Move,
    End,
}

/// <summary>
/// One edge ruler (FR-UI-09). Paints ticks and labels against the canvas's current view, in whatever
/// unit the view preferences name.
///
/// <para><b>Docked as a SIBLING of the canvas, never as a container around it.</b> Every GuiVerify
/// check derives its sample points from <c>CanvasSampling.CanvasRegion</c>, which reads the canvas
/// control's own bounds and works — its own remarks say so — because every control the shell docks is a
/// DIRECT child of the window. Nesting the canvas inside a ruler container would break that conversion
/// in every on-screen check at once, silently, with nothing failing to compile.</para>
///
/// <para>Siblings work because <c>DockLayout</c> arranges in CHILD ORDER: registered after the tool rail
/// (Left) and the panel pane (Right) and before the canvas (Fill), each ruler spans exactly the space
/// those two leave, which is the canvas extent. <c>ShellWindowBuilder</c> records the same ordering rule
/// for the rail itself.</para>
/// </summary>
public sealed class RulerControl : Control
{
    /// <summary>
    /// Thickness of the ruler band. Wide enough for a label at the default density and no wider: the
    /// band is taken off the canvas, and the canvas is what a person is actually looking at.
    /// </summary>
    public const int ThicknessPx = EditorMetrics.RulerThickness; // metrics-exempt: public alias of EditorMetrics.RulerThickness

    /// <summary>
    /// The band's thickness for a document (v0.32, §3.4): the widest label of its largest coordinate plus
    /// 6 px, so no number is clipped. Never narrower than four digits: every document up to 9,999 px gets
    /// the band an empty window starts with, so opening or switching between ordinary documents never
    /// moves the canvas. Computed per document and never from the zoom, so it cannot loop with auto-fit.
    /// </summary>
    public static int ThicknessFor(SizeI canvas)
    {
        int largest = Math.Max(FourDigits, Math.Max(canvas.Width, canvas.Height));
        var measured = ThemeRenderer.MeasureText(
            largest.ToString(CultureInfo.InvariantCulture),
            LabelSize,
            ThemeManager.Current.FontWeightNormal
        );
        return Math.Max(ThicknessPx, (int)MathF.Ceiling(measured.Width) + 6);
    }

    private const int FourDigits = 9999;

    public RulerControl(RulerOrientation orientation)
    {
        Orientation = orientation;
        int thickness = ThicknessFor(default);
        if (orientation == RulerOrientation.Horizontal)
            Height = thickness;
        else
            Width = thickness;
    }

    public RulerOrientation Orientation { get; }

    private const float MajorTickFraction = 0.62f;
    private const float MinorTickFraction = 0.30f;
    internal const float LabelSize = 9f;
    private const float VerticalLabelHeight = 12f;

    /// <summary>
    /// What the ruler is measuring. Null until a document is open, which is also what makes the band
    /// paint empty rather than inventing an origin — a ruler with no document has nothing to say.
    /// </summary>
    public Func<RulerView?>? View { get; set; }

    /// <summary>
    /// Where the canvas's content origin sits inside THIS ruler's own local DIP space, resolved per
    /// paint from the two controls' arranged bounds.
    ///
    /// <para>It is not (0,0). <c>DockLayout</c> arranges in child order and takes each edge dock out of
    /// what is left, so the left band — registered first — spans the full height including the strip the
    /// top band later occupies, and therefore owns the corner square where they meet. Its own top is one
    /// band ABOVE the canvas's; the top band, starting beside it, shares the canvas's left edge exactly.
    /// A ruler that assumed its leading edge was the document origin would rule the whole vertical edge
    /// off by a band — silently, since every tick would still be in the right order.</para>
    ///
    /// <para>Null means (0,0), which is what a ruler with no canvas beside it should assume.</para>
    /// </summary>
    public Func<PointD>? CanvasOrigin { get; set; }

    /// <summary>
    /// A guide being pulled out of this band (FR-UI-09), reported in the CANVAS's own local PHYSICAL
    /// pixel space — the space <c>CanvasPointerEvent.Physical</c> works in, so a drag started here and
    /// one started on the canvas are expressed identically and share one session.
    ///
    /// <para>The band deliberately does NOT decide what the drag means. The guide it creates runs
    /// PERPENDICULAR to the ruler, so its position is a coordinate on the ruler's cross axis, which this
    /// control has no view transform for — it is handed one origin and one scale, along its own axis
    /// only. Reporting the pointer and letting the caller resolve it is what keeps the two axes from
    /// being confused, which would draw the guide at right angles to the one a person just dragged.</para>
    ///
    /// <para>Null makes the band inert, which is what a ruler with no document beside it should be.</para>
    /// </summary>
    public Action<RulerDragPhase, PointD>? GuideDrag { get; set; }

    private bool _dragging;

    /// <summary>This ruler's lead along its OWN axis — the along-axis half of <see cref="CanvasOrigin"/>.</summary>
    private double LeadDip
    {
        get
        {
            if (CanvasOrigin?.Invoke() is not { } origin)
                return 0;
            return Orientation == RulerOrientation.Horizontal ? origin.X : origin.Y;
        }
    }

    /// <summary>
    /// Found by walking to the window, exactly as <c>CanvasControl</c> does and for the same reason: the
    /// scale is only knowable once the control has a window ancestor, and caching it would go stale
    /// through WM_DPICHANGED, which repositions the window without changing its LOGICAL size.
    /// </summary>
    private float DpiScale
    {
        get
        {
            for (var ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
                if (ancestor is Window window)
                    return window.DpiScale;
            return 1f;
        }
    }

    // The framework declares these hooks protected internal, which across an assembly boundary an
    // override may only narrow to protected (CS0507) — so they cannot be driven from the test project
    // directly. Each forwards to an internal twin that carries the work, exactly as CanvasControl does.
    protected override void OnMouseDown(MouseButton button, int x, int y) => HandleMouseDown(button, x, y);

    protected override void OnMouseMove(int x, int y) => HandleMouseMove(x, y);

    protected override void OnMouseUp(MouseButton button, int x, int y) => HandleMouseUp(button, x, y);

    internal void HandleMouseDown(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left || GuideDrag is null)
            return;
        _dragging = true;
        // The drag leaves this control almost immediately — that is the point of it — so the band has to
        // hold the capture or every sample after the first would go to the canvas underneath.
        CaptureMouse();
        GuideDrag(RulerDragPhase.Begin, ToCanvasPhysical(x, y));
    }

    internal void HandleMouseMove(int x, int y)
    {
        if (_dragging)
            GuideDrag?.Invoke(RulerDragPhase.Move, ToCanvasPhysical(x, y));
    }

    internal void HandleMouseUp(MouseButton button, int x, int y)
    {
        if (!_dragging || button != MouseButton.Left)
            return;
        _dragging = false;
        if (HasMouseCapture)
            ReleaseMouseCapture();
        GuideDrag?.Invoke(RulerDragPhase.End, ToCanvasPhysical(x, y));
    }

    /// <summary>
    /// This control's own DIPs as canvas-local physical pixels. A NEGATIVE result means the pointer is
    /// still inside the band, which is exactly what the drop-back-to-delete rule reads.
    /// </summary>
    private PointD ToCanvasPhysical(int x, int y)
    {
        var origin = CanvasOrigin?.Invoke() ?? new PointD(0, 0);
        double dpi = DpiScale;
        return new PointD((x - origin.X) * dpi, (y - origin.Y) * dpi);
    }

    // The framework declares OnPaintContent protected internal; across the assembly boundary the override is
    // protected, so the test project reaches it through this.
    internal void PaintForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var tokens = Tokens;
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, tokens.SurfaceHeader);

        if (View?.Invoke() is not { } view)
            return;

        bool horizontal = Orientation == RulerOrientation.Horizontal;
        float thickness = horizontal ? contentArea.Height : contentArea.Width;
        // The ruler is laid out in DIPs and the view transform works in physical pixels (see
        // CanvasViewState's own remarks), so the length handed to the tick walk is converted and each
        // tick is converted back. Mixing the two is the failure that puts every tick in the right
        // ORDER at the wrong place, which reads as a ruler that is merely miscalibrated.
        float lengthDip = horizontal ? contentArea.Width : contentArea.Height;
        // The band runs from its own edge; the DOCUMENT runs from the canvas's, which is `lead` into
        // the band on whichever ruler owns the corner square. Ticks are asked for over the canvas's
        // span, not the band's, and each is placed from the canvas's edge.
        double lead = LeadDip;

        foreach (
            var tick in RulerScale.Ticks(view.OriginDocumentPx, (lengthDip - lead) * DpiScale, view.Scale, view.Unit, view.Ppi)
        )
        {
            float offset = (float)RulerScale.OffsetDip(tick.DocumentPosition, view.OriginDocumentPx, view.Scale, lead, DpiScale);
            if (offset < 0 || offset > lengthDip)
                continue;

            float length = thickness * (tick.IsMajor ? MajorTickFraction : MinorTickFraction);
            if (horizontal)
            {
                float x = contentArea.X + offset;
                ctx.DrawLine(
                    x,
                    contentArea.Y + contentArea.Height - length,
                    x,
                    contentArea.Y + contentArea.Height,
                    tokens.ForegroundSubtle
                );
                // Paint is not clipped to the band, so a label that would run past its end is
                // dropped rather than drawn over whatever sits beside the band.
                if (tick.Label is { } label && x + 2 + LabelWidth(label) <= contentArea.X + contentArea.Width)
                    ctx.DrawText(
                        label,
                        tokens.FontFamily,
                        LabelSize,
                        0,
                        tokens.ForegroundMuted,
                        x + 2,
                        contentArea.Y,
                        60,
                        contentArea.Height - length,
                        hAlign: 0,
                        vAlign: 1
                    );
            }
            else
            {
                float y = contentArea.Y + offset;
                ctx.DrawLine(
                    contentArea.X + contentArea.Width - length,
                    y,
                    contentArea.X + contentArea.Width,
                    y,
                    tokens.ForegroundSubtle
                );
                // The vertical ruler labels BELOW its tick rather than beside it: rotated text is the
                // conventional answer and the drawing context has no rotation seam, so the number sits
                // in the band's width, which is why ThicknessFor sizes the band to its widest number.
                if (tick.Label is { } label && y + 1 + VerticalLabelHeight <= contentArea.Y + contentArea.Height)
                    ctx.DrawText(
                        label,
                        tokens.FontFamily,
                        LabelSize,
                        0,
                        tokens.ForegroundMuted,
                        contentArea.X,
                        y + 1,
                        // Under its own tick, so the label has the band's width (ThicknessFor sizes it).
                        contentArea.Width,
                        VerticalLabelHeight,
                        hAlign: 0,
                        vAlign: 0
                    );
            }
        }
    }

    private static float LabelWidth(string label) =>
        ThemeRenderer.MeasureText(label, LabelSize, ThemeManager.Current.FontWeightNormal).Width;
}

/// <summary>
/// Everything a ruler needs from the canvas and the document, resolved per paint. A record rather than
/// a pile of properties so a stale combination cannot be assembled — the scale and the origin must come
/// from the same view, or the ticks are drawn for a frame that no longer exists.
/// </summary>
public readonly record struct RulerView(double OriginDocumentPx, double Scale, double Ppi, RulerUnit Unit);
