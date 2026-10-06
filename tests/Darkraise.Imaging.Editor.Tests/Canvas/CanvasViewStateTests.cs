using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class CanvasViewStateTests
{
    [Fact]
    public void DocumentToScreen_SubtractsTheOriginThenMultipliesByScale()
    {
        var view = new CanvasViewState(2.0, new PointD(10, 20));

        var screen = view.DocumentToScreen(new PointD(110, 120));

        // (110-10)*2 and (120-20)*2. A round-trip test alone cannot catch a dropped Scale factor,
        // because dropping it on both sides still round-trips exactly.
        Assert.Equal(200.0, screen.X, 9);
        Assert.Equal(200.0, screen.Y, 9);
    }

    [Fact]
    public void ScreenToDocument_IsTheExactInverse_AtANonUnitScaleAndOffsetOrigin()
    {
        var view = new CanvasViewState(1.5, new PointD(10.5, -20.25));
        var doc = new PointD(123.5, 77.25);

        var back = view.ScreenToDocument(view.DocumentToScreen(doc));

        Assert.Equal(doc.X, back.X, 9);
        Assert.Equal(doc.Y, back.Y, 9);
    }

    [Fact]
    public void Constructor_ClampsScaleToTheFrUi01Range()
    {
        Assert.Equal(ZoomLadder.MinScale, new CanvasViewState(0.001, default).Scale);
        Assert.Equal(ZoomLadder.MaxScale, new CanvasViewState(1000.0, default).Scale);
    }

    [Fact]
    public void WithZoomAtCursor_HoldsTheDocumentPointUnderTheCursor_AndAdvancesOneRung()
    {
        var view = new CanvasViewState(1.0, new PointD(0, 0));
        var cursor = new PointD(400, 300);
        var before = view.ScreenToDocument(cursor);

        var zoomed = view.WithZoomAtCursor(+1, cursor);
        var after = zoomed.ScreenToDocument(cursor);

        Assert.Equal(1.25, zoomed.Scale);
        Assert.Equal(before.X, after.X, 9);
        Assert.Equal(before.Y, after.Y, 9);
        // The origin genuinely re-anchored: a WithZoomAtCursor that only changed Scale would leave
        // the origin at (0,0) and still satisfy nothing else here.
        Assert.Equal(80.0, zoomed.DocumentOrigin.X, 9);
        Assert.Equal(60.0, zoomed.DocumentOrigin.Y, 9);
    }

    [Fact]
    public void WithScaleAtCursor_HoldsTheAnchor_ForAnAbsoluteScale()
    {
        var view = new CanvasViewState(0.25, new PointD(500, 500));
        var cursor = new PointD(120, 80);
        var before = view.ScreenToDocument(cursor);

        var actual = view.WithScaleAtCursor(1.0, cursor); // Ctrl+1

        Assert.Equal(1.0, actual.Scale);
        Assert.Equal(before.X, actual.ScreenToDocument(cursor).X, 9);
        Assert.Equal(before.Y, actual.ScreenToDocument(cursor).Y, 9);
    }

    [Fact]
    public void WithPan_MovesTheOriginByTheNegatedPhysicalDeltaOverScale()
    {
        var view = new CanvasViewState(2.0, new PointD(100, 100));

        var panned = view.WithPan(new PointD(20, -10));

        // Dragging the content 20 physical px right at 200% pulls the origin 10 document px LEFT.
        Assert.Equal(90.0, panned.DocumentOrigin.X, 9);
        Assert.Equal(105.0, panned.DocumentOrigin.Y, 9);
        Assert.Equal(2.0, panned.Scale);
    }

    [Fact]
    public void NoDrift_TheDocumentPointUnderAFixedCursorSurvives1000LadderOps()
    {
        var view = new CanvasViewState(1.0, new PointD(0, 0));
        var cursor = new PointD(417, 293);
        var anchored = view.ScreenToDocument(cursor);
        var rng = new Random(1234);

        for (var i = 0; i < 1000; i++)
            view = view.WithZoomAtCursor(rng.Next(2) == 0 ? +1 : -1, cursor);

        // This is the quantity that can actually drift. Asserting "Scale is still a ladder member"
        // is true by construction for any implementation and proves nothing.
        var still = view.ScreenToDocument(cursor);
        Assert.Equal(anchored.X, still.X, 6);
        Assert.Equal(anchored.Y, still.Y, 6);
    }

    [Fact]
    public void ToViewportSpec_AtOrBelow100Percent_RequestsScreenResolution()
    {
        var view = new CanvasViewState(0.5, new PointD(10, 20));

        var spec = view.ToViewportSpec(new SizeI(800, 600), MonitorProfileId.Default);

        Assert.Equal(new RectD(10, 20, 1600, 1200), spec.DocumentRect);
        Assert.Equal(0.5, spec.Scale); // the engine picks its own pyramid level from this
        Assert.Equal(new SizeI(800, 600), spec.OutputPixels);
        Assert.Equal(MonitorProfileId.Default, spec.Monitor);
    }

    [Fact]
    public void ToViewportSpec_Above100Percent_RequestsVisibleDocumentPixelsOneToOne()
    {
        var view = new CanvasViewState(4.0, new PointD(10, 20));

        var spec = view.ToViewportSpec(new SizeI(800, 600), MonitorProfileId.Default);

        Assert.Equal(new RectD(10, 20, 200, 150), spec.DocumentRect);
        Assert.Equal(1.0, spec.Scale); // engine renders 1:1; the retained bitmap is drawn scaled up
        Assert.Equal(new SizeI(200, 150), spec.OutputPixels); // NOT the 800x600 screen surface
    }

    [Fact]
    public void ToViewportSpec_RejectsAZeroAreaOutputSurface() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new CanvasViewState(1.0, default).ToViewportSpec(
                new SizeI(0, 600),
                MonitorProfileId.Default
            )
        );

    [Fact]
    public void TranslationFrom_AnUnchangedView_IsZero()
    {
        var view = new CanvasViewState(2.0, new PointD(100, 50));

        Assert.Equal(new PointD(0, 0), view.TranslationFrom(view));
    }

    [Fact]
    public void TranslationFrom_APannedView_ShiftsByTheOriginDeltaInScreenPixels()
    {
        // The bitmap was rendered with document (100,50) at the surface origin; the view has since
        // moved to (90,50), so that same document pixel now belongs 10 document px further right —
        // 20 physical px at 2x. Drawing the stale bitmap 20 px right is what makes the drag track
        // the cursor before the engine's next frame lands.
        var rendered = new CanvasViewState(2.0, new PointD(100, 50));
        var current = new CanvasViewState(2.0, new PointD(90, 30));

        var offset = current.TranslationFrom(rendered);

        Assert.NotNull(offset);
        Assert.Equal(20.0, offset!.Value.X, 9);
        Assert.Equal(40.0, offset.Value.Y, 9);
    }

    [Fact]
    public void TranslationFrom_ADifferentScale_IsNull()
    {
        // Doc 12 asks for translation only. Scaling a stale bitmap would show the picture at a size
        // it was never rendered at, which reads as a wrong zoom rather than as a frame of latency.
        var rendered = new CanvasViewState(1.0, new PointD(0, 0));
        var current = new CanvasViewState(2.0, new PointD(0, 0));

        Assert.Null(current.TranslationFrom(rendered));
    }

    [Fact]
    public void TranslationFrom_AScaleDifferingByOneUlp_StillTranslates()
    {
        // Scale is stored through Math.Clamp and arrives from ladder arithmetic, so an exact equality
        // test would drop the offset for a view that never actually zoomed and make the pan stutter
        // for one frame at unpredictable moments.
        // Math.BitIncrement, NOT 1.0 + double.Epsilon: double.Epsilon is the smallest denormal
        // (~4.9e-324), so adding it at magnitude 1.0 is bit-identical to 1.0 and would silently
        // re-test the zero-difference case instead of the tolerance boundary this exists for.
        var rendered = new CanvasViewState(1.0, new PointD(10, 0));
        var current = new CanvasViewState(Math.BitIncrement(1.0), new PointD(0, 0));

        Assert.NotNull(current.TranslationFrom(rendered));
    }
}
