namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using static Darkraise.Tests.Games.DontStarve.Anim.AnimEditingKit;

public class AnimFrameBoundsTests
{
    private readonly BuildEditKit.Rig rig = new();

    private IAnimSymbolSource Symbols => Source(rig);

    [Theory]
    [InlineData(1f, 0f, 0f, 1f, 0f, 0f, 3f, -2f, 16f, 16f)]
    [InlineData(2f, 0f, 0f, 2f, 10f, 0f, 16f, -4f, 32f, 32f)]
    [InlineData(0f, 1f, -1f, 0f, 0f, 0f, 2f, 3f, 16f, 16f)]
    [InlineData(-1f, 0f, 0f, 1f, 0f, 0f, -3f, -2f, 16f, 16f)]
    [InlineData(1f, 0f, 0f, 1f, 0.25f, 0.5f, 3.25f, -1.5f, 16f, 16f)]
    public void Measure_MapsTheSymbolQuadsThroughTheElementMatrix_InFloatsAtScaleOne(
        float a,
        float b,
        float c,
        float d,
        float tx,
        float ty,
        float x,
        float y,
        float w,
        float h
    )
    {
        var frame = Frame(0, El("arm", tx, ty, a: a, b: b, c: c, d: d));

        var r = AnimFrameBounds.Measure(frame, Symbols);

        Assert.Equal((x, y, w, h), Box(r));
        Assert.Empty(r.UnresolvedElements);
    }

    [Fact]
    public void Measure_UnionsElements_AndIgnoresZ()
    {
        var frame = Frame(0, El("arm"), El("head", tx: 40) with { Z = -99f });

        var r = AnimFrameBounds.Measure(frame, Symbols);

        Assert.Equal((25.5f, -1f, 61f, 18f), Box(r));
        Assert.Equal(StoredZ, frame.Elements[0].Z);
    }

    [Fact]
    public void Measure_UsesTheSymbolFrameThatCoversTheElementsFrameNumber()
    {
        var r = AnimFrameBounds.Measure(Frame(0, El("arm", symbolFrame: 1)), Symbols);

        Assert.Equal((0f, 0f, 16f, 16f), Box(r));
    }

    [Fact]
    public void Measure_OfAnEmptyFrame_IsZeroWithNothingUnresolved()
    {
        var r = AnimFrameBounds.Measure(Frame(5), Symbols);

        Assert.Equal((0f, 0f, 0f, 0f), Box(r));
        Assert.Empty(r.UnresolvedElements);
    }

    [Fact]
    public void Measure_ListsUnresolvedElements_AndUnionsTheRest()
    {
        var frame = Frame(0, El("tail"), El("arm"), El("arm", symbolFrame: 9));

        var r = AnimFrameBounds.Measure(frame, Symbols);

        Assert.Equal(new[] { 0, 2 }, r.UnresolvedElements);
        Assert.Equal((3f, -2f, 16f, 16f), Box(r));
    }

    [Fact]
    public void Refresh_SetsTheMeasuredBox_WhenEveryElementResolves()
    {
        var frame = Frame(1, El("arm"));
        (frame.Y, frame.Width, frame.Height) = (2, 3, 4);

        Assert.Equal(0, AnimFrameBounds.Refresh(frame, Symbols, keepStoredWhenUnresolved: true));

        Assert.Equal((3f, -2f, 16f, 16f), Box(frame));
    }

    [Fact]
    public void Refresh_KeepsTheStoredBox_WhenAnElementIsUnresolvedAndTheFrameIsKept()
    {
        var frame = Frame(1, El("tail"), El("arm"));

        Assert.Equal(1, AnimFrameBounds.Refresh(frame, Symbols, keepStoredWhenUnresolved: true));

        Assert.Equal((1f, 0f, 10f, 10f), Box(frame));
    }

    [Fact]
    public void Refresh_OfANewFrame_UsesTheResolvedUnion_ButKeepsTheSeedWhenNothingResolves()
    {
        var partly = Frame(1, El("tail"), El("arm"));
        Assert.Equal(1, AnimFrameBounds.Refresh(partly, Symbols, keepStoredWhenUnresolved: false));
        Assert.Equal((3f, -2f, 16f, 16f), Box(partly));

        var none = Frame(1, El("tail"));
        Assert.Equal(1, AnimFrameBounds.Refresh(none, Symbols, keepStoredWhenUnresolved: false));
        Assert.Equal((1f, 0f, 10f, 10f), Box(none));
    }

    [Fact]
    public void Refresh_ZeroesAnEmptyFrame_EvenWithoutSymbols_AndLeavesAFullOneAloneWithoutSymbols()
    {
        var empty = Frame(7);
        Assert.Equal(0, AnimFrameBounds.Refresh(empty, null, keepStoredWhenUnresolved: true));
        Assert.Equal((0f, 0f, 0f, 0f), Box(empty));

        var full = Frame(7, El("arm"));
        Assert.Equal(0, AnimFrameBounds.Refresh(full, null, keepStoredWhenUnresolved: true));
        Assert.Equal((7f, 0f, 10f, 10f), Box(full));
    }

    [Fact]
    public void ApplyKleiZ_WritesIOverNTimesTenMinusFive_AndTouchesNothingElse()
    {
        var frame = Frame(1, El("arm", tx: 1), El("head", tx: 2), El("arm", tx: 3), El("head", tx: 4));
        var before = frame.Elements.ToArray();

        AnimFrameBounds.ApplyKleiZ(frame);

        Assert.Equal(new[] { -5f, -2.5f, 0f, 2.5f }, Zs(frame));
        Assert.Equal(before.Select(e => e with { Z = 0 }), frame.Elements.Select(e => e with { Z = 0 }));
        Assert.Equal((1f, 0f, 10f, 10f), Box(frame));
    }

    [Fact]
    public void ApplyKleiZ_MatchesTheFormulaBitForBit_ForOddCounts_AndAcceptsAnEmptyFrame()
    {
        var three = Frame(0, El("arm"), El("arm"), El("arm"));
        AnimFrameBounds.ApplyKleiZ(three);
        Assert.Equal(
            new[] { KleiZ(0, 3), KleiZ(1, 3), KleiZ(2, 3) }.Select(BitConverter.SingleToInt32Bits),
            Zs(three).Select(BitConverter.SingleToInt32Bits)
        );

        var one = Frame(0, El("arm"));
        AnimFrameBounds.ApplyKleiZ(one);
        Assert.Equal(new[] { -5f }, Zs(one));

        AnimFrameBounds.ApplyKleiZ(Frame(0));
    }
}
