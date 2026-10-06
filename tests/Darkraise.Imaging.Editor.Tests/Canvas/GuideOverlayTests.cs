using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// The guide gesture (FR-UI-09), as a model rather than as a control: drag one out of a band, drag it
/// again to move it, drop it back on the band to delete it — and each of those is exactly ONE thing the
/// document is asked to do, so each is exactly one undo step.
///
/// <para>Positions here are canvas-local PHYSICAL pixels, which is what both drag sources speak. A
/// NEGATIVE coordinate on the guide's own axis means the pointer is back over the band it came from,
/// which is what makes delete-by-drop-back a coordinate rather than a flag.</para>
/// </summary>
public sealed class GuideOverlayTests
{
    private static CanvasViewState View(
        double scale = 1.0,
        double originX = 0,
        double originY = 0
    ) => new(scale, new PointD(originX, originY));

    private static (GuideOverlay Overlay, List<GuideDrop> Drops) NewOverlay(params Guide[] existing)
    {
        var drops = new List<GuideDrop>();
        var overlay = new GuideOverlay
        {
            Source = () => [.. existing],
            Commit = drop =>
            {
                drops.Add(drop);
                return Task.CompletedTask;
            },
        };
        return (overlay, drops);
    }

    /// <summary>
    /// The top band measures ACROSS and yields a guide that runs across — so its position is a Y
    /// coordinate, read from where the pointer was released rather than from where the drag began.
    /// Getting this backwards produces a guide at right angles to the one a person just drew.
    /// </summary>
    [Fact]
    public async Task ADragOutOfTheTopBandAddsAHorizontalGuideWhereItWasDropped()
    {
        var (overlay, drops) = NewOverlay();

        overlay.BeginFromRuler(GuideOrientation.Horizontal, new PointD(400, 0), View());
        overlay.Update(new PointD(400, 120), View());
        await overlay.EndAsync(new PointD(400, 250), View());

        var drop = Assert.Single(drops);
        Assert.Equal(GuideDropAction.Add, drop.Action);
        Assert.Equal(GuideOrientation.Horizontal, drop.Guide.Orientation);
        Assert.Equal(250, drop.Guide.Position, 6);
    }

    [Fact]
    public async Task ADragOutOfTheLeftBandAddsAVerticalGuide()
    {
        var (overlay, drops) = NewOverlay();

        overlay.BeginFromRuler(GuideOrientation.Vertical, new PointD(0, 300), View());
        await overlay.EndAsync(new PointD(180, 300), View());

        var drop = Assert.Single(drops);
        Assert.Equal(GuideDropAction.Add, drop.Action);
        Assert.Equal(GuideOrientation.Vertical, drop.Guide.Orientation);
        Assert.Equal(180, drop.Guide.Position, 6);
    }

    /// <summary>
    /// The view is not the identity in the ordinary case — a picture is scrolled and zoomed — so the
    /// released position has to come through <c>ScreenToDocument</c>. A drag that recorded screen pixels
    /// would put the guide at the right place on the glass and the wrong place in the picture, and would
    /// look correct until the view moved.
    /// </summary>
    [Fact]
    public async Task ThePositionIsInDocumentSpaceNotOnTheGlass()
    {
        var (overlay, drops) = NewOverlay();
        var view = View(scale: 2.0, originX: 50, originY: 90);

        overlay.BeginFromRuler(GuideOrientation.Horizontal, new PointD(0, 0), view);
        await overlay.EndAsync(new PointD(0, 400), view);

        Assert.Equal(90 + (400 / 2.0), Assert.Single(drops).Guide.Position, 6);
    }

    /// <summary>A guide pulled out and put straight back was never created, so nothing is asked of the
    /// document — not an add followed by a delete, which would be two undo steps for one aborted
    /// gesture.</summary>
    [Fact]
    public async Task AGuidePutStraightBackAsksTheDocumentForNothing()
    {
        var (overlay, drops) = NewOverlay();

        overlay.BeginFromRuler(GuideOrientation.Horizontal, new PointD(400, 4), View());
        overlay.Update(new PointD(400, 60), View());
        await overlay.EndAsync(new PointD(400, -3), View());

        Assert.Empty(drops);
        Assert.False(overlay.IsDragging);
    }

    [Fact]
    public async Task APressOnAnExistingGuideMovesIt()
    {
        var guide = new Guide(new GuideId(7), GuideOrientation.Vertical, 200);
        var (overlay, drops) = NewOverlay(guide);

        Assert.True(overlay.BeginOnCanvas(new PointD(202, 500), View()));
        await overlay.EndAsync(new PointD(340, 500), View());

        var drop = Assert.Single(drops);
        Assert.Equal(GuideDropAction.Move, drop.Action);
        Assert.Equal(new GuideId(7), drop.Guide.Id);
        Assert.Equal(340, drop.Guide.Position, 6);
    }

    /// <summary>
    /// Dropping a guide back on the band it came from removes it. The same gesture in the other
    /// direction, which is how a person gets rid of a guide without hunting for a menu row.
    /// </summary>
    [Fact]
    public async Task DroppingAGuideBackOnItsBandDeletesIt()
    {
        var guide = new Guide(new GuideId(3), GuideOrientation.Horizontal, 120);
        var (overlay, drops) = NewOverlay(guide);

        Assert.True(overlay.BeginOnCanvas(new PointD(500, 121), View()));
        await overlay.EndAsync(new PointD(500, -6), View());

        var drop = Assert.Single(drops);
        Assert.Equal(GuideDropAction.Delete, drop.Action);
        Assert.Equal(new GuideId(3), drop.Guide.Id);
    }

    /// <summary>
    /// One gesture, one command, whichever way it ends. A drag that reported per move — the obvious way
    /// to write a live preview — would fill the history panel with a hundred Move Guide entries and make
    /// a single Ctrl+Z nudge the guide by a pixel.
    /// </summary>
    [Fact]
    public async Task AWholeDragIsOneCommandHoweverManyMovesItTook()
    {
        var (overlay, drops) = NewOverlay(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 100)
        );

        Assert.True(overlay.BeginOnCanvas(new PointD(100, 0), View()));
        for (int x = 101; x < 160; x++)
            overlay.Update(new PointD(x, 0), View());
        await overlay.EndAsync(new PointD(160, 0), View());

        Assert.Single(drops);
    }

    /// <summary>
    /// The grab radius is in SCREEN pixels, so it has to shrink in document units as the view zooms in.
    /// A fixed document tolerance would grab from eighty screen pixels away at 12% and from one at 800%.
    /// </summary>
    [Fact]
    public void TheGrabRadiusIsMeasuredOnTheGlassNotInThePicture()
    {
        var (zoomedOut, _) = NewOverlay(new Guide(new GuideId(1), GuideOrientation.Vertical, 100));
        var (zoomedIn, _) = NewOverlay(new Guide(new GuideId(1), GuideOrientation.Vertical, 100));

        // 20 document pixels away: inside the radius at 25%, far outside it at 800%.
        Assert.True(zoomedOut.BeginOnCanvas(new PointD(120 * 0.25, 0), View(scale: 0.25)));
        Assert.False(zoomedIn.BeginOnCanvas(new PointD(120 * 8.0, 0), View(scale: 8.0)));
    }

    [Fact]
    public void APressNowhereNearAGuideIsLeftToTheTool()
    {
        var (overlay, _) = NewOverlay(new Guide(new GuideId(1), GuideOrientation.Vertical, 100));

        Assert.False(overlay.BeginOnCanvas(new PointD(400, 400), View()));
        Assert.False(overlay.IsDragging);
    }

    /// <summary>Hidden guides are not grabbable: a line nobody can see must not swallow a press.</summary>
    [Fact]
    public void AHiddenGuideCannotBeGrabbed()
    {
        var (overlay, _) = NewOverlay(new Guide(new GuideId(1), GuideOrientation.Vertical, 100));
        overlay.Visible = () => false;

        Assert.False(overlay.BeginOnCanvas(new PointD(100, 0), View()));
    }

    /// <summary>
    /// The live drag replaces the guide it is moving rather than joining it, so a moving guide is drawn
    /// once. Drawing both would show the line apparently splitting in two as it is dragged.
    /// </summary>
    [Fact]
    public void ADraggedGuideIsPaintedOnceAtItsLivePosition()
    {
        var (overlay, _) = NewOverlay(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 100),
            new Guide(new GuideId(2), GuideOrientation.Horizontal, 40)
        );

        Assert.True(overlay.BeginOnCanvas(new PointD(100, 0), View()));
        overlay.Update(new PointD(260, 0), View());

        var painted = overlay.ForPaint();
        Assert.Equal(2, painted.Length);
        Assert.Equal(260, painted.Single(g => g.Id == new GuideId(1)).Position, 6);
    }

    [Fact]
    public void ANewGuideIsPaintedBeforeItIsCommitted()
    {
        var (overlay, _) = NewOverlay(new Guide(new GuideId(1), GuideOrientation.Vertical, 100));

        overlay.BeginFromRuler(GuideOrientation.Horizontal, new PointD(0, 30), View());

        Assert.Equal(2, overlay.ForPaint().Length);
    }

    /// <summary>
    /// A new guide must not reuse a live id, or the first move afterwards would drag whichever line the
    /// engine found first under that id.
    /// </summary>
    [Fact]
    public void ANewGuideTakesAnIdNothingElseHolds()
    {
        ImmutableArray<Guide> existing =
        [
            new(new GuideId(1), GuideOrientation.Vertical, 10),
            new(new GuideId(9), GuideOrientation.Horizontal, 20),
        ];

        Assert.Equal(new GuideId(10), GuideOverlay.NextId(existing));
        Assert.Equal(new GuideId(1), GuideOverlay.NextId([]));
    }

    [Fact]
    public async Task ACancelledDragAsksTheDocumentForNothing()
    {
        var (overlay, drops) = NewOverlay(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 100)
        );

        Assert.True(overlay.BeginOnCanvas(new PointD(100, 0), View()));
        overlay.Cancel();
        await overlay.EndAsync(new PointD(300, 0), View());

        Assert.Empty(drops);
    }
}
