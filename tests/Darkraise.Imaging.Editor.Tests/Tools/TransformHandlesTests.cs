using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class TransformHandlesTests
{
    private static readonly RectD Source = new(0, 0, 100, 50);

    [Fact]
    public void TheEightHandlesSitOnTheCornersAndEdgeMidpoints()
    {
        var p = TransformHandles.Positions(Source);

        Assert.Equal(new PointD(0, 0), p[TransformHandleId.TopLeft]);
        Assert.Equal(new PointD(50, 0), p[TransformHandleId.Top]);
        Assert.Equal(new PointD(100, 0), p[TransformHandleId.TopRight]);
        Assert.Equal(new PointD(100, 25), p[TransformHandleId.Right]);
        Assert.Equal(new PointD(100, 50), p[TransformHandleId.BottomRight]);
        Assert.Equal(new PointD(50, 50), p[TransformHandleId.Bottom]);
        Assert.Equal(new PointD(0, 50), p[TransformHandleId.BottomLeft]);
        Assert.Equal(new PointD(0, 25), p[TransformHandleId.Left]);
        Assert.Equal(8, p.Count);
    }

    [Fact]
    public void APointNearACornerHitsThatCorner()
    {
        Assert.Equal(
            TransformHandleId.TopLeft,
            TransformHandles.HitTest(Source, new PointD(2, 2), toleranceDoc: 5)
        );
    }

    [Fact]
    public void APointBetweenTwoHandlesTakesTheNearerOne()
    {
        // Left edge midpoint is (0,25) and the top-left corner is (0,0); (0,20) is nearer the midpoint.
        Assert.Equal(
            TransformHandleId.Left,
            TransformHandles.HitTest(Source, new PointD(0, 20), toleranceDoc: 30)
        );
    }

    [Fact]
    public void APointJustOutsideACornerRotates()
    {
        Assert.Equal(
            TransformHandleId.Rotate,
            TransformHandles.HitTest(Source, new PointD(-8, -8), toleranceDoc: 5)
        );
    }

    [Fact]
    public void APointFarFromEverythingHitsNothing()
    {
        Assert.Equal(
            TransformHandleId.None,
            TransformHandles.HitTest(Source, new PointD(400, 400), toleranceDoc: 5)
        );
    }

    [Fact]
    public void DraggingTheRightHandleScalesInXOnly()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Right,
            from: new PointD(100, 25),
            to: new PointD(200, 25),
            KeyModifiers.None
        );

        // The left edge is the fixed opposite edge: x=0 stays, x=100 doubles to 200, y is untouched.
        AssertPoint(new PointD(0, 0), m.Transform(new PointD(0, 0)));
        AssertPoint(new PointD(200, 0), m.Transform(new PointD(100, 0)));
        AssertPoint(new PointD(200, 50), m.Transform(new PointD(100, 50)));
    }

    [Fact]
    public void DraggingTheBottomHandleScalesInYOnly()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Bottom,
            from: new PointD(50, 50),
            to: new PointD(50, 100),
            KeyModifiers.None
        );

        AssertPoint(new PointD(100, 100), m.Transform(new PointD(100, 50)));
        AssertPoint(new PointD(100, 0), m.Transform(new PointD(100, 0)));
    }

    [Fact]
    public void ShiftConstrainsACornerDragToTheSourceAspect()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.BottomRight,
            from: new PointD(100, 50),
            to: new PointD(200, 60),
            KeyModifiers.Shift
        );

        // x doubles (100→200 about the fixed top-left), so y doubles too: the 60 is ignored in favour of
        // the larger factor, which is what keeps the picture's proportions.
        AssertPoint(new PointD(200, 100), m.Transform(new PointD(100, 50)));
    }

    [Fact]
    public void ShiftDoesNotConstrainAnEdgeDrag()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Right,
            from: new PointD(100, 25),
            to: new PointD(200, 25),
            KeyModifiers.Shift
        );

        // An edge handle scales one axis by definition; applying the aspect constraint to it would make
        // Shift+edge behave as Shift+corner, which is not what either does.
        AssertPoint(new PointD(200, 50), m.Transform(new PointD(100, 50)));
    }

    [Fact]
    public void AltScalesAboutTheCentre()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Right,
            from: new PointD(100, 25),
            to: new PointD(150, 25),
            KeyModifiers.Alt
        );

        // Centre (50,25) fixed: the right edge goes to 150, so the left edge goes to -50.
        AssertPoint(new PointD(50, 25), m.Transform(new PointD(50, 25)));
        AssertPoint(new PointD(-50, 25), m.Transform(new PointD(0, 25)));
    }

    [Fact]
    public void AHandleThatHasNotMovedIsTheIdentity()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.BottomRight,
            from: new PointD(100, 50),
            to: new PointD(100, 50),
            KeyModifiers.None
        );

        AssertPoint(new PointD(37, 11), m.Transform(new PointD(37, 11)));
    }

    [Fact]
    public void NoHandleIsTheIdentity()
    {
        Assert.Equal(
            Matrix3x2D.Identity,
            TransformHandles.MatrixFor(
                Source,
                TransformHandleId.None,
                new PointD(0, 0),
                new PointD(99, 99),
                KeyModifiers.None
            )
        );
    }

    [Fact]
    public void RotatingAQuarterTurnAboutTheCentreLandsWhereItShould()
    {
        var centre = new PointD(50, 25);
        // From due east of the centre to due south of it: a quarter turn clockwise in screen
        // coordinates, where y grows downward.
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Rotate,
            from: new PointD(150, 25),
            to: new PointD(50, 125),
            KeyModifiers.None
        );

        AssertPoint(centre, m.Transform(centre));
        AssertPoint(new PointD(50, 125), m.Transform(new PointD(150, 25)));
    }

    [Theory]
    [InlineData(7, 0)]
    [InlineData(8, 15)]
    [InlineData(22, 15)]
    [InlineData(23, 30)]
    [InlineData(-8, -15)]
    public void ShiftSnapsRotationToFifteenDegrees(double raw, double expected)
    {
        Assert.Equal(expected, TransformHandles.SnapRotation(raw), 6);
    }

    [Fact]
    public void TheSkewSetIsExactlyTheFourEdgeHandles()
    {
        Assert.Equal(
            new[]
            {
                TransformHandleId.Top,
                TransformHandleId.Right,
                TransformHandleId.Bottom,
                TransformHandleId.Left,
            },
            TransformHandles.Skew
        );
    }

    [Fact]
    public void CtrlDraggingTheTopHandleSkewsHorizontally()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Top,
            from: new PointD(50, 0),
            to: new PointD(70, 0),
            KeyModifiers.Ctrl
        );

        // A signed check on the shear component itself, not just "not identity": the wrong sign or the
        // wrong axis (M21 instead of M12) would pass a looser assertion but fails this one.
        Assert.Equal(-0.4, m.M12, 6);
        Assert.Equal(0.0, m.M21, 6);
        AssertPoint(new PointD(0, 50), m.Transform(new PointD(0, 50))); // bottom edge fixed
        AssertPoint(new PointD(70, 0), m.Transform(new PointD(50, 0))); // handle moves as dragged
        AssertPoint(new PointD(20, 0), m.Transform(new PointD(0, 0))); // whole top edge slides together
    }

    [Fact]
    public void CtrlDraggingTheBottomHandleSkewsTheOppositeWayFromTop()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Bottom,
            from: new PointD(50, 50),
            to: new PointD(80, 50),
            KeyModifiers.Ctrl
        );

        // The fixed edge flips to the top, so the same rightward drag now yields a POSITIVE M12 — the
        // opposite sign from dragging Top the same way — which is what keeps Top and Bottom symmetric
        // rather than both leaning the same direction.
        Assert.Equal(0.6, m.M12, 6);
        AssertPoint(new PointD(50, 0), m.Transform(new PointD(50, 0))); // top edge fixed
        AssertPoint(new PointD(80, 50), m.Transform(new PointD(50, 50))); // handle moves as dragged
    }

    [Fact]
    public void CtrlDraggingTheRightHandleSkewsVertically()
    {
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Right,
            from: new PointD(100, 25),
            to: new PointD(100, 45),
            KeyModifiers.Ctrl
        );

        // The other shear axis: Right/Left move y as a function of x, so it is M21, not M12, that
        // carries the signal here.
        Assert.Equal(0.0, m.M12, 6);
        Assert.Equal(0.2, m.M21, 6);
        AssertPoint(new PointD(0, 25), m.Transform(new PointD(0, 25))); // left edge fixed
        AssertPoint(new PointD(100, 45), m.Transform(new PointD(100, 25))); // handle moves as dragged
        AssertPoint(new PointD(100, 20), m.Transform(new PointD(100, 0))); // top-right shares the shift
    }

    [Fact]
    public void DraggingTheTopHandleWithoutCtrlStillScales()
    {
        // The existing scale gesture must not regress now that Ctrl means something on the same handle.
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Top,
            from: new PointD(50, 0),
            to: new PointD(50, -25),
            KeyModifiers.None
        );

        Assert.Equal(0.0, m.M12, 6);
        Assert.Equal(0.0, m.M21, 6);
        AssertPoint(new PointD(100, 50), m.Transform(new PointD(100, 50))); // bottom edge fixed
        AssertPoint(new PointD(100, -25), m.Transform(new PointD(100, 0))); // top edge stretches up
    }

    [Fact]
    public void CtrlDraggingACornerHandleDoesNotSkew()
    {
        // Skew is an edge gesture; a corner has no single edge to shear along, so Ctrl is ignored there.
        PointD from = new(100, 50),
            to = new(140, 50);
        var withoutCtrl = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.BottomRight,
            from,
            to,
            KeyModifiers.None
        );
        var withCtrl = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.BottomRight,
            from,
            to,
            KeyModifiers.Ctrl
        );

        Assert.Equal(withoutCtrl, withCtrl);
        Assert.Equal(0.0, withCtrl.M12, 6);
        Assert.Equal(0.0, withCtrl.M21, 6);
    }

    [Fact]
    public void CtrlOnTheRotateBandStillRotates()
    {
        // The rotate band is not a handle at all in TransformHandleId.Scaling terms; Ctrl must not
        // divert it into a skew.
        PointD from = new(150, 25),
            to = new(50, 125);
        var withoutCtrl = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Rotate,
            from,
            to,
            KeyModifiers.None
        );
        var withCtrl = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Rotate,
            from,
            to,
            KeyModifiers.Ctrl
        );

        Assert.Equal(withoutCtrl, withCtrl);
    }

    [Fact]
    public void ShiftDoesNotAffectASkew()
    {
        // Shift already only constrains a corner's aspect; skew is edge-only, so Shift stays a no-op —
        // ruled out explicitly rather than left untested.
        PointD from = new(50, 0),
            to = new(70, 0);
        var ctrlOnly = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Top,
            from,
            to,
            KeyModifiers.Ctrl
        );
        var ctrlShift = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Top,
            from,
            to,
            KeyModifiers.Ctrl | KeyModifiers.Shift
        );

        Assert.Equal(ctrlOnly, ctrlShift);
    }

    [Fact]
    public void CtrlAltSkewsAboutTheCentreInsteadOfTheOppositeEdge()
    {
        // Alt keeps its usual meaning of pivoting from the centre rather than the opposite edge, so
        // unlike the plain-Ctrl case, the bottom edge now moves too — in the opposite direction from
        // the top, since both sides shear away from the fixed centre.
        var m = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Top,
            from: new PointD(50, 0),
            to: new PointD(70, 0),
            KeyModifiers.Ctrl | KeyModifiers.Alt
        );

        Assert.Equal(-0.8, m.M12, 6);
        AssertPoint(new PointD(50, 25), m.Transform(new PointD(50, 25))); // centre fixed
        AssertPoint(new PointD(70, 0), m.Transform(new PointD(50, 0))); // handle moves as dragged
        AssertPoint(new PointD(30, 50), m.Transform(new PointD(50, 50))); // bottom edge moves oppositely
    }

    [Fact]
    public void ShiftDoesNotAffectASkewEvenWithAlt()
    {
        PointD from = new(50, 0),
            to = new(70, 0);
        var ctrlAlt = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Top,
            from,
            to,
            KeyModifiers.Ctrl | KeyModifiers.Alt
        );
        var ctrlAltShift = TransformHandles.MatrixFor(
            Source,
            TransformHandleId.Top,
            from,
            to,
            KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift
        );

        Assert.Equal(ctrlAlt, ctrlAltShift);
    }

    private static QuadD Square() =>
        new(new PointD(0, 0), new PointD(100, 0), new PointD(100, 100), new PointD(0, 100));

    [Fact]
    public void HandlesSitOnTheQuadsCornersAndEdgeMidpoints()
    {
        var quad = TransformHandles.Apply(
            Matrix3x2D.Rotation(Math.PI / 2, new PointD(50, 50)),
            Square()
        );
        var positions = TransformHandles.Positions(quad);

        // A quarter turn about the centre takes the top-left corner to the top-right.
        Assert.Equal(100, positions[TransformHandleId.TopLeft].X, 6);
        Assert.Equal(0, positions[TransformHandleId.TopLeft].Y, 6);
        Assert.Equal(100, positions[TransformHandleId.Top].X, 6);
        Assert.Equal(50, positions[TransformHandleId.Top].Y, 6);
    }

    [Fact]
    public void HitTestFindsAHandleWhereTheTransformedFrameIs()
    {
        var quad = TransformHandles.Apply(Matrix3x2D.Translation(300, 0), Square());

        Assert.Equal(
            TransformHandleId.TopLeft,
            TransformHandles.HitTest(quad, new PointD(302, 1), 8)
        );
        Assert.Equal(TransformHandleId.None, TransformHandles.HitTest(quad, new PointD(2, 1), 8));
    }

    [Fact]
    public void DistortMovesOneCornerAlone()
    {
        var moved = TransformHandles.Distort(
            Square(),
            TransformHandleId.TopRight,
            new PointD(20, -10)
        );

        Assert.Equal(new PointD(120, -10), moved.TopRight);
        Assert.Equal(new PointD(0, 0), moved.TopLeft);
        Assert.Equal(new PointD(100, 100), moved.BottomRight);
    }

    // Every arm, with a near-diagonal delta of (7, 5): the axis comes from the caller, so the drag's other
    // component is dropped whichever of the two is larger.
    [Theory]
    [InlineData(TransformHandleId.TopLeft, true, 7, 0, TransformHandleId.TopRight, 93, 0)]
    [InlineData(TransformHandleId.TopRight, true, 107, 0, TransformHandleId.TopLeft, -7, 0)]
    [InlineData(
        TransformHandleId.BottomRight,
        true,
        107,
        100,
        TransformHandleId.BottomLeft,
        -7,
        100
    )]
    [InlineData(TransformHandleId.BottomLeft, true, 7, 100, TransformHandleId.BottomRight, 93, 100)]
    [InlineData(TransformHandleId.TopLeft, false, 0, 5, TransformHandleId.BottomLeft, 0, 95)]
    [InlineData(TransformHandleId.BottomLeft, false, 0, 105, TransformHandleId.TopLeft, 0, -5)]
    [InlineData(TransformHandleId.TopRight, false, 100, 5, TransformHandleId.BottomRight, 100, 95)]
    [InlineData(
        TransformHandleId.BottomRight,
        false,
        100,
        105,
        TransformHandleId.TopRight,
        100,
        -5
    )]
    public void PerspectiveMovesTheCornerAndMirrorsItsNeighbourAlongTheGivenAxis(
        TransformHandleId corner,
        bool horizontal,
        double movedX,
        double movedY,
        TransformHandleId neighbour,
        double neighbourX,
        double neighbourY
    )
    {
        var square = Square();
        var result = TransformHandles.Perspective(square, corner, new PointD(7, 5), horizontal);

        Assert.Equal(new PointD(movedX, movedY), CornerOf(result, corner));
        Assert.Equal(new PointD(neighbourX, neighbourY), CornerOf(result, neighbour));
        foreach (var other in Corners)
        {
            if (other != corner && other != neighbour)
                Assert.Equal(CornerOf(square, other), CornerOf(result, other));
        }
    }

    private static readonly TransformHandleId[] Corners =
    [
        TransformHandleId.TopLeft,
        TransformHandleId.TopRight,
        TransformHandleId.BottomRight,
        TransformHandleId.BottomLeft,
    ];

    private static PointD CornerOf(in QuadD q, TransformHandleId id) =>
        id switch
        {
            TransformHandleId.TopLeft => q.TopLeft,
            TransformHandleId.TopRight => q.TopRight,
            TransformHandleId.BottomRight => q.BottomRight,
            _ => q.BottomLeft,
        };

    [Fact]
    public void AnEdgeDragOnAQuadScalesItsBoundsAndCarriesAllFourCorners()
    {
        var quad = TransformHandles.Distort(
            Square(),
            TransformHandleId.TopRight,
            new PointD(20, 0)
        );
        var wider = TransformHandles.AffineDrag(
            quad,
            TransformHandleId.Right,
            new PointD(120, 50),
            new PointD(240, 50),
            KeyModifiers.None
        );

        // Bounds 0..120 stretched to 0..240 about the left edge: every x doubles.
        Assert.Equal(new PointD(240, 0), wider.TopRight);
        Assert.Equal(new PointD(200, 100), wider.BottomRight);
        Assert.Equal(new PointD(0, 0), wider.TopLeft);
    }

    [Fact]
    public void AnAltDragOnAQuadScalesAboutTheCentreOfItsBounds()
    {
        var quad = TransformHandles.Distort(
            Square(),
            TransformHandleId.TopRight,
            new PointD(20, 0)
        );
        var wider = TransformHandles.AffineDrag(
            quad,
            TransformHandleId.Right,
            new PointD(120, 50),
            new PointD(180, 50),
            KeyModifiers.Alt
        );

        // Bounds 0..120 centre on x = 60; the right edge moves 60 out, so every x doubles about 60.
        Assert.Equal(new PointD(180, 0), wider.TopRight);
        Assert.Equal(new PointD(-60, 0), wider.TopLeft);
    }

    private static void AssertPoint(PointD expected, PointD actual)
    {
        Assert.Equal(expected.X, actual.X, 6);
        Assert.Equal(expected.Y, actual.Y, 6);
    }
}
