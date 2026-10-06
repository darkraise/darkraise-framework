using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// How hard snapping pulls, and what it is allowed to pull towards (FR-UI-09).
///
/// <para>The tolerance is measured on the GLASS. A tolerance fixed in document pixels would grab from
/// ten screen pixels at 100% and from eighty at 12%, so the same drag would feel loose or sticky
/// depending only on the zoom — which is the failure this whole type exists to avoid.</para>
/// </summary>
public sealed class SnapPolicyTests
{
    private static readonly ImmutableArray<Guide> AGuideAtOneHundred =
    [
        new(new GuideId(1), GuideOrientation.Vertical, 100),
    ];

    private static SnapContext Context(
        double scale = 1.0,
        bool enabled = true,
        bool guidesVisible = true,
        bool gridVisible = false,
        int gridSpacing = 20
    ) =>
        new(
            enabled,
            scale,
            new SizeI(4000, 3000),
            AGuideAtOneHundred,
            guidesVisible,
            gridSpacing,
            gridVisible
        );

    [Fact]
    public void APointNearAGuideLandsOnIt()
    {
        var snapped = SnapPolicy.Snap(new PointD(104, 500), Context());

        Assert.Equal(100, snapped.X, 6);
        Assert.Equal(500, snapped.Y, 6);
    }

    [Fact]
    public void APointNowhereNearAnythingIsLeftWhereItIs()
    {
        var snapped = SnapPolicy.Snap(new PointD(400, 500), Context());

        Assert.Equal(400, snapped.X, 6);
    }

    /// <summary>
    /// The global toggle. With snapping off a drag must land exactly where the pointer was, which is
    /// the only reason the setting exists.
    /// </summary>
    [Fact]
    public void NothingSnapsWhenSnappingIsOff()
    {
        var snapped = SnapPolicy.Snap(new PointD(104, 500), Context(enabled: false));

        Assert.Equal(104, snapped.X, 6);
    }

    /// <summary>
    /// The same SCREEN distance at both ends of the zoom ladder. Forty document pixels is five on screen
    /// at 12.5% and grabs; four document pixels is thirty-two on screen at 800% and does not.
    /// </summary>
    [Fact]
    public void TheGrabIsTheSameDistanceOnTheGlassAtEveryZoom()
    {
        Assert.Equal(100, SnapPolicy.Snap(new PointD(140, 0), Context(scale: 0.125)).X, 6);
        Assert.Equal(104, SnapPolicy.Snap(new PointD(104, 0), Context(scale: 8.0)).X, 6);
    }

    /// <summary>
    /// A guide nobody can see must not pull a drag: an invisible target is indistinguishable from the
    /// pointer being wrong, and the visibility toggle is the only control a person has over it.
    /// </summary>
    [Fact]
    public void AHiddenGuideIsNotASnapTarget()
    {
        var snapped = SnapPolicy.Snap(new PointD(104, 500), Context(guidesVisible: false));

        Assert.Equal(104, snapped.X, 6);
    }

    [Fact]
    public void AHiddenGridIsNotASnapTargetAndAShownOneIs()
    {
        Assert.Equal(302, SnapPolicy.Snap(new PointD(302, 500), Context()).X, 6);
        Assert.Equal(300, SnapPolicy.Snap(new PointD(302, 500), Context(gridVisible: true)).X, 6);
    }

    /// <summary>
    /// Canvas edges are always offered. The edge of the picture is visible by definition, and lining
    /// something up with it is the commonest thing anyone does with snapping.
    /// </summary>
    [Fact]
    public void TheEdgesOfThePictureAlwaysPull()
    {
        var snapped = SnapPolicy.Snap(new PointD(3, 2997), Context(guidesVisible: false));

        Assert.Equal(0, snapped.X, 6);
        Assert.Equal(3000, snapped.Y, 6);
    }

    [Fact]
    public void ADegenerateViewLeavesThePointAlone()
    {
        Assert.Equal(104, SnapPolicy.Snap(new PointD(104, 0), Context(scale: 0)).X, 6);
    }
}
