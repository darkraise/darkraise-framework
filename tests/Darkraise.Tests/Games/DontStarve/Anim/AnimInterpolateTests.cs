namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using static Darkraise.Tests.Games.DontStarve.Anim.AnimEditingKit;

public class AnimInterpolateTests
{
    private readonly BuildEditKit.Rig rig = new();

    private static void Near(float expected, float actual, float tolerance = 1e-4f) =>
        Assert.True(MathF.Abs(expected - actual) <= tolerance, $"expected {expected}, got {actual}");

    private static AnimDecomposition Parts(AnimElement e) => AnimMatrix.Decompose(e.A, e.B, e.C, e.D)!.Value;

    private static AnimElement Arm(float rotation, float scale, float tx)
    {
        var (a, b, c, d) = AnimMatrix.Compose(new AnimDecomposition(rotation, scale, scale, 0));
        return new AnimElement(KleiHash.Of("arm"), 0, KleiHash.Of("arm"), a, b, c, d, tx, 0, StoredZ);
    }

    [Fact]
    public void Run_ReplacesTheFramesBetween_WithPositionScaleAndRotationLinearInT()
    {
        var doc = new AnimFile();
        var v = Add(
            doc,
            "idle",
            "rig",
            All,
            Frame(0, Arm(0, 1, 0), El("head", tx: 7)),
            Frame(50),
            Frame(51),
            Frame(100, Arm(90, 3, 100), El("tail"))
        );
        var first = v.Frames[0];
        var last = v.Frames[3];
        var firstElements = first.Elements.ToArray();
        var lastElements = last.Elements.ToArray();
        first.Events.Add(KleiHash.Of("step"));
        v.Frames[1].Events.Add(KleiHash.Of("gone"));

        Assert.Null(AnimInterpolate.Run(v, 0, 3, 3, null));

        Assert.Equal(5, v.Frames.Count);
        Assert.Same(first, v.Frames[0]);
        Assert.Same(last, v.Frames[4]);
        Assert.Equal(firstElements, first.Elements);
        Assert.Equal(lastElements, last.Elements);
        Assert.Equal(new[] { KleiHash.Of("step") }, first.Events);
        for (int j = 1; j <= 3; j++)
        {
            var frame = v.Frames[j];
            var arm = frame.Elements[0];
            var parts = Parts(arm);
            Near(25f * j, arm.Tx);
            Near(0, arm.Ty);
            Near(22.5f * j, parts.RotationDegrees, 1e-3f);
            Near(1f + 0.5f * j, parts.ScaleX);
            Near(1f + 0.5f * j, parts.ScaleY);
            Near(0, parts.SkewDegrees, 1e-3f);
            Assert.Empty(frame.Events);
            Assert.Equal(new[] { -5f, KleiZ(1, 2) }, Zs(frame));
        }
        Assert.Equal(firstElements[1] with { Z = KleiZ(1, 2) }, v.Frames[1].Elements[1]);
        Assert.Equal(lastElements[1] with { Z = KleiZ(1, 2) }, v.Frames[2].Elements[1]);
        Assert.Equal(lastElements[1] with { Z = KleiZ(1, 2) }, v.Frames[3].Elements[1]);
    }

    [Fact]
    public void Run_TurnsTheShorterWayRound()
    {
        var doc = new AnimFile();
        var v = Add(doc, "idle", "rig", All, Frame(0, Arm(170, 1, 0)), Frame(1, Arm(-170, 1, 0)));

        Assert.Null(AnimInterpolate.Run(v, 0, 1, 3, null));

        Near(175, Parts(v.Frames[1].Elements[0]).RotationDegrees, 1e-3f);
        Near(-175, Parts(v.Frames[3].Elements[0]).RotationDegrees, 1e-3f);
    }

    [Fact]
    public void Run_InterpolatesTheRawMatrix_WhenEitherSideCannotBeDecomposed()
    {
        var doc = new AnimFile();
        var collapsed = El("arm", a: 0, d: 0);
        var v = Add(doc, "idle", "rig", All, Frame(0, collapsed), Frame(1, El("arm", tx: 10, a: 2, d: 2)));

        Assert.Null(AnimInterpolate.Run(v, 0, 1, 1, null));

        var mid = v.Frames[1].Elements[0];
        Near(1, mid.A);
        Near(0, mid.B);
        Near(0, mid.C);
        Near(1, mid.D);
        Near(5, mid.Tx);
    }

    [Fact]
    public void Run_PairsTheKthOccurrenceOfASymbolAndLayer()
    {
        var doc = new AnimFile();
        var v = Add(
            doc,
            "idle",
            "rig",
            All,
            Frame(0, El("arm", tx: 0, layer: "l"), El("arm", tx: 100, layer: "l")),
            Frame(1, El("arm", tx: 10, layer: "l"), El("arm", tx: 110, layer: "l"))
        );

        Assert.Null(AnimInterpolate.Run(v, 0, 1, 1, null));

        Assert.Equal(new[] { 5f, 105f }, v.Frames[1].Elements.Select(e => e.Tx));
    }

    [Fact]
    public void Run_BetweenAdjacentFrames_InsertsTheGeneratedFrames()
    {
        var doc = new AnimFile();
        var v = Add(doc, "idle", "rig", All, Frame(0, El("arm")), Frame(100, El("arm", tx: 100)));
        var ends = v.Frames.ToArray();

        Assert.Null(AnimInterpolate.Run(v, 0, 1, 2, null));

        Assert.Equal(4, v.Frames.Count);
        Assert.Same(ends[0], v.Frames[0]);
        Assert.Same(ends[1], v.Frames[3]);
        Near(100f / 3f, v.Frames[1].Elements[0].Tx);
        Near(200f / 3f, v.Frames[2].Elements[0].Tx);
    }

    [Fact]
    public void Run_SeedsGeneratedBoundsFromTheEndsWithoutSymbols_AndMeasuresThemWithSymbols()
    {
        var doc = new AnimFile();
        var v = Add(doc, "idle", "rig", All, Frame(0, El("arm")), Frame(100, El("arm", tx: 100)));

        Assert.Null(AnimInterpolate.Run(v, 0, 1, 3, null));
        Assert.Equal((25f, 0f, 10f, 10f), Box(v.Frames[1]));
        Assert.Equal((75f, 0f, 10f, 10f), Box(v.Frames[3]));

        var doc2 = new AnimFile();
        var w = Add(doc2, "idle", "rig", All, Frame(0, El("arm")), Frame(100, El("arm", tx: 100)));
        Assert.Null(AnimInterpolate.Run(w, 0, 1, 3, Source(rig)));
        Assert.Equal((28f, -2f, 16f, 16f), Box(w.Frames[1]));
        Assert.Equal((53f, -2f, 16f, 16f), Box(w.Frames[2]));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(-1, 2)]
    [InlineData(0, 9)]
    public void Run_RefusesWithoutTwoOrderedFramesOfTheAnimation_AndChangesNothing(int a, int b)
    {
        var doc = new AnimFile();
        var v = Add(doc, "idle", "rig", All, Frame(0, El("arm")), Frame(1), Frame(2, El("arm")));
        byte[] before = Bytes(doc);

        Assert.Equal("Select two frames to interpolate between.", AnimInterpolate.Run(v, a, b, 2, null));

        Assert.Equal(before, Bytes(doc));
    }

    [Fact]
    public void Run_WithFewerThanOneGeneratedFrame_Throws()
    {
        var doc = new AnimFile();
        var v = Add(doc, "idle", "rig", All, Frame(0), Frame(1));

        Assert.Throws<ArgumentOutOfRangeException>(() => AnimInterpolate.Run(v, 0, 1, 0, null));
    }
}
