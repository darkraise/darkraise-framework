namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using static Darkraise.Tests.Games.DontStarve.Anim.AnimEditingKit;

public class AnimEditingTests
{
    private readonly BuildEditKit.Rig rig = new();

    private IAnimSymbolSource Symbols => Source(rig);

    private static (AnimFile File, Animation V) Fixture(params AnimFrame[] frames)
    {
        var file = new AnimFile();
        file.Names.Add("arm");
        file.Names.Add("head");
        return (file, Add(file, "idle", "rig", All, frames));
    }

    [Fact]
    public void TheCollisionNamesReallyCollide()
    {
        Assert.NotEqual(CollideA, CollideB);
        Assert.Equal(KleiHash.Of(CollideA), KleiHash.Of(CollideB));
    }

    // --- elements ---

    [Fact]
    public void AddElement_PutsTheSymbolInFront_AtTheOriginWithIdentity_AndWritesKleiZ()
    {
        var (file, v) = Fixture(Frame(100, El("arm"), El("head")), Frame(200, El("arm")));
        var otherFrame = v.Frames[1].Elements.ToArray();

        Assert.Null(AnimEditing.AddElement(file, v, 0, KleiHash.Of("tail"), "tail", 3, null));

        var frame = v.Frames[0];
        Assert.Equal(new AnimElement(KleiHash.Of("tail"), 3, KleiHash.Of("tail"), 1, 0, 0, 1, 0, 0, -5f), frame.Elements[0]);
        Assert.Equal(new[] { KleiHash.Of("arm"), KleiHash.Of("head") }, frame.Elements.Skip(1).Select(e => e.SymbolHash));
        Assert.Equal(new[] { -5f, KleiZ(1, 3), KleiZ(2, 3) }, Zs(frame));
        Assert.Equal((100f, 0f, 10f, 10f), Box(frame));
        Assert.Equal(new[] { "arm", "head", "rig", "tail" }, Names(file));
        Assert.Equal(otherFrame, v.Frames[1].Elements);
        Assert.Equal((200f, 0f, 10f, 10f), Box(v.Frames[1]));
    }

    [Fact]
    public void AddElement_WithSymbols_MeasuresTheFrame_ButKeepsStoredBoundsForAnUnresolvedSymbol()
    {
        var (file, v) = Fixture(Frame(100, El("head")), Frame(100, El("head")));

        Assert.Null(AnimEditing.AddElement(file, v, 0, KleiHash.Of("arm"), "arm", 0, Symbols));
        Assert.Equal((0f, -1f, 32f, 18f), Box(v.Frames[0]));

        Assert.Null(AnimEditing.AddElement(file, v, 1, KleiHash.Of("tail"), "tail", 0, Symbols));
        Assert.Equal((100f, 0f, 10f, 10f), Box(v.Frames[1]));
    }

    [Fact]
    public void AddElement_RefusesAHashCollisionWithAStoredName_AndChangesNothing()
    {
        var (file, v) = Fixture(Frame(100, El("arm")));
        file.Names.Add(CollideA);
        byte[] before = Bytes(file);

        string? refusal = AnimEditing.AddElement(file, v, 0, KleiHash.Of(CollideB), CollideB, 0, null);

        Assert.Equal($"{CollideB} has the same hash as {CollideA}; choose another name.", refusal);
        Assert.Equal(before, Bytes(file));
    }

    [Fact]
    public void RemoveElements_DropsTheSelection_RewritesZ_AndRemeasures()
    {
        var (file, v) = Fixture(Frame(100, El("arm"), El("head"), El("arm", tx: 9), El("head", tx: 8)));
        var survivors = new[] { v.Frames[0].Elements[1], v.Frames[0].Elements[3] };

        Assert.Null(AnimEditing.RemoveElements(file, v, 0, [2, 0], Symbols));

        var frame = v.Frames[0];
        Assert.Equal(survivors.Select(e => e with { Z = 0 }), frame.Elements.Select(e => e with { Z = 0 }));
        Assert.Equal(new[] { KleiZ(0, 2), KleiZ(1, 2) }, Zs(frame));
        Assert.Equal((4f, 0f, 40f, 16f), Box(frame));
        Assert.Equal(new[] { "arm", "head", "rig" }, Names(file));
    }

    [Fact]
    public void RemoveElements_OfEveryElement_StoresEmptyBounds()
    {
        var (file, v) = Fixture(Frame(100, El("arm"), El("head")));

        Assert.Null(AnimEditing.RemoveElements(file, v, 0, [0, 1], null));

        Assert.Empty(v.Frames[0].Elements);
        Assert.Equal((0f, 0f, 0f, 0f), Box(v.Frames[0]));
    }

    [Fact]
    public void RemoveElements_WithAnEmptySelection_ChangesNothing_AndABadIndexThrows()
    {
        var (file, v) = Fixture(Frame(100, El("arm")));
        byte[] before = Bytes(file);

        Assert.Null(AnimEditing.RemoveElements(file, v, 0, [], null));
        Assert.Equal(before, Bytes(file));
        Assert.Throws<ArgumentOutOfRangeException>(() => AnimEditing.RemoveElements(file, v, 0, [1], null));
        Assert.Equal(before, Bytes(file));
    }

    [Theory]
    [InlineData(0, 2, new[] { 1, 2, 0 })]
    [InlineData(2, 0, new[] { 2, 0, 1 })]
    [InlineData(1, 0, new[] { 1, 0, 2 })]
    public void MoveElement_PutsTheElementAtTheIndex_AndRewritesZ(int from, int to, int[] expectedOrder)
    {
        var (_, v) = Fixture(Frame(100, El("arm", tx: 10), El("arm", tx: 20), El("arm", tx: 30)));

        Assert.Null(AnimEditing.MoveElement(v, 0, from, to, null));

        Assert.Equal(expectedOrder.Select(i => 10f * (i + 1)), v.Frames[0].Elements.Select(e => e.Tx));
        Assert.Equal(new[] { KleiZ(0, 3), KleiZ(1, 3), KleiZ(2, 3) }, Zs(v.Frames[0]));
    }

    [Fact]
    public void MoveElement_ToItsOwnIndex_ChangesNothing()
    {
        var (file, v) = Fixture(Frame(100, El("arm", tx: 10), El("arm", tx: 20)));
        byte[] before = Bytes(file);

        Assert.Null(AnimEditing.MoveElement(v, 0, 1, 1, Symbols));

        Assert.Equal(before, Bytes(file));
    }

    [Fact]
    public void SetElement_ReplacesTheElement_KeepsItsZ_AndRemeasures()
    {
        var (_, v) = Fixture(Frame(100, El("arm"), El("head")));
        var untouched = v.Frames[0].Elements[1];

        Assert.Null(AnimEditing.SetElement(v, 0, 0, El("arm", tx: 40) with { Z = 99f }, Symbols));

        var frame = v.Frames[0];
        Assert.Equal(40f, frame.Elements[0].Tx);
        Assert.Equal(StoredZ, frame.Elements[0].Z);
        Assert.Equal(untouched, frame.Elements[1]);
        Assert.Equal((17.5f, -1f, 67f, 18f), Box(frame));
    }

    [Fact]
    public void TransformElements_PremultipliesEachTargetOnce_AndLeavesTheRestBitForBit()
    {
        var (_, v) = Fixture(
            Frame(1, El("arm", tx: 10), El("head", tx: 20)),
            Frame(2, El("arm", tx: 10), El("head", tx: 20)),
            Frame(77, El("arm", tx: 10))
        );
        var untouched = new[] { v.Frames[0].Elements[1], v.Frames[1].Elements[0] };

        Assert.Null(AnimEditing.TransformElements(v, [(0, 0), (1, 1), (1, 1)], AnimAffine.ScaleAbout(2, 2, 0, 0), Symbols));

        var scaled = v.Frames[0].Elements[0];
        Assert.Equal(
            (2f, 0f, 0f, 2f, 20f, 0f, StoredZ),
            (scaled.A, scaled.B, scaled.C, scaled.D, scaled.Tx, scaled.Ty, scaled.Z)
        );
        var head = v.Frames[1].Elements[1];
        Assert.Equal((2f, 0f, 0f, 2f, 40f, 0f), (head.A, head.B, head.C, head.D, head.Tx, head.Ty));
        Assert.Equal(untouched, new[] { v.Frames[0].Elements[1], v.Frames[1].Elements[0] });
        Assert.Equal((77f, 0f, 10f, 10f), Box(v.Frames[2]));
        Assert.Equal((23f, -4f, 38f, 32f), Box(v.Frames[0]));
    }

    [Fact]
    public void DuplicateElements_InsertsEachCopyDirectlyInFrontOfItsSource_AndRewritesZ()
    {
        var (_, v) = Fixture(Frame(100, El("arm", tx: 10), El("arm", tx: 20), El("arm", tx: 30)));

        Assert.Null(AnimEditing.DuplicateElements(v, 0, [2, 0], null));

        Assert.Equal(new[] { 10f, 10f, 20f, 30f, 30f }, v.Frames[0].Elements.Select(e => e.Tx));
        Assert.Equal(Enumerable.Range(0, 5).Select(i => KleiZ(i, 5)), Zs(v.Frames[0]));
    }

    // --- frames ---

    [Fact]
    public void InsertFrame_AddsAnEmptyFrameAfterTheIndex()
    {
        var (_, v) = Fixture(Frame(1, El("arm")), Frame(2), Frame(3));

        Assert.Null(AnimEditing.InsertFrame(v, 0));

        Assert.Equal(new[] { 1f, 0f, 2f, 3f }, v.Frames.Select(f => f.X));
        Assert.Empty(v.Frames[1].Elements);
        Assert.Empty(v.Frames[1].Events);
        Assert.Equal((0f, 0f, 0f, 0f), Box(v.Frames[1]));

        Assert.Null(AnimEditing.InsertFrame(v, -1));
        Assert.Empty(v.Frames[0].Elements);
        Assert.Throws<ArgumentOutOfRangeException>(() => AnimEditing.InsertFrame(v, 5));
    }

    [Fact]
    public void DuplicateFrames_PutsEachCopyDirectlyAfterItsSource_WithKleiZAndTheSameBounds()
    {
        var (_, v) = Fixture(Frame(1, El("arm"), El("head")), Frame(2), Frame(3, El("arm")));
        v.Frames[0].Events.Add(KleiHash.Of("step"));
        var originals = v.Frames.ToArray();

        Assert.Null(AnimEditing.DuplicateFrames(v, [2, 0]));

        Assert.Equal(new[] { 1f, 1f, 2f, 3f, 3f }, v.Frames.Select(f => f.X));
        Assert.Same(originals[0], v.Frames[0]);
        Assert.Same(originals[1], v.Frames[2]);
        Assert.Same(originals[2], v.Frames[3]);
        var copy = v.Frames[1];
        Assert.NotSame(originals[0], copy);
        Assert.Equal(originals[0].Events, copy.Events);
        Assert.Equal(new[] { -5f, KleiZ(1, 2) }, Zs(copy));
        Assert.Equal(new[] { StoredZ, StoredZ }, Zs(originals[0]));
        Assert.Equal(Box(originals[0]), Box(copy));
    }

    [Fact]
    public void DeleteFrames_RemovesTheSelection_AndRefusesToEmptyTheAnimation()
    {
        var (file, v) = Fixture(Frame(1), Frame(2), Frame(3), Frame(4));

        Assert.Null(AnimEditing.DeleteFrames(v, [1, 2]));
        Assert.Equal(new[] { 1f, 4f }, v.Frames.Select(f => f.X));

        byte[] before = Bytes(file);
        Assert.Equal("An animation needs at least one frame.", AnimEditing.DeleteFrames(v, [0, 1]));
        Assert.Equal(before, Bytes(file));
    }

    [Theory]
    [InlineData(new[] { 1, 2 }, 1, new[] { 0, 3, 1, 2, 4 })]
    [InlineData(new[] { 1 }, -1, new[] { 1, 0, 2, 3, 4 })]
    [InlineData(new[] { 0, 2 }, 1, new[] { 1, 0, 3, 2, 4 })]
    [InlineData(new[] { 2 }, 2, new[] { 0, 1, 3, 4, 2 })]
    [InlineData(new[] { 1, 2 }, -5, new[] { 1, 2, 0, 3, 4 })]
    [InlineData(new[] { 3, 4 }, 1, new[] { 0, 1, 2, 3, 4 })]
    [InlineData(new[] { 0 }, -1, new[] { 0, 1, 2, 3, 4 })]
    public void MoveFrames_MovesTheSelectionByDelta_ClampedToTheAnimation(int[] selected, int delta, int[] expected)
    {
        var (_, v) = Fixture(Enumerable.Range(0, 5).Select(i => Frame(i)).ToArray());
        var before = v.Frames.ToArray();

        Assert.Null(AnimEditing.MoveFrames(v, selected, delta));

        Assert.Equal(expected.Select(i => before[i]), v.Frames);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(30f)]
    [InlineData(120f)]
    public void SetFrameRate_AcceptsOneToOneHundredTwenty(float rate)
    {
        var (_, v) = Fixture(Frame(1));

        Assert.Null(AnimEditing.SetFrameRate(v, rate));

        Assert.Equal(rate, v.FrameRate);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(121f)]
    [InlineData(float.NaN)]
    public void SetFrameRate_RefusesOutOfRangeRates_AndChangesNothing(float rate)
    {
        var (_, v) = Fixture(Frame(1));

        Assert.Equal("Frame rate must be between 1 and 120.", AnimEditing.SetFrameRate(v, rate));

        Assert.Equal(30f, v.FrameRate);
    }

    // --- events ---

    [Fact]
    public void AddEvent_WritesTheHashOnTheFrame_AppendsTheName_AndIgnoresARepeat()
    {
        var (file, v) = Fixture(Frame(1));

        Assert.Null(AnimEditing.AddEvent(file, v, 0, "  footstep "));
        Assert.Null(AnimEditing.AddEvent(file, v, 0, "footstep"));

        Assert.Equal(new[] { KleiHash.Of("footstep") }, v.Frames[0].Events);
        Assert.Equal(new[] { "arm", "head", "rig", "footstep" }, Names(file));
    }

    [Fact]
    public void AddEvent_AcceptsACaseVariantOfAStoredName_WithoutANewEntry()
    {
        var (file, v) = Fixture(Frame(1));
        file.Names.Add("Footstep");

        Assert.Null(AnimEditing.AddEvent(file, v, 0, "footstep"));

        Assert.Equal(new[] { KleiHash.Of("footstep") }, v.Frames[0].Events);
        Assert.Equal(new[] { "arm", "head", "rig", "Footstep" }, Names(file));
    }

    [Fact]
    public void AddEvent_RefusesAHashCollision_AndChangesNothing_AndABlankNameThrows()
    {
        var (file, v) = Fixture(Frame(1));
        file.Names.Add(CollideA);
        byte[] before = Bytes(file);

        Assert.Equal(
            $"{CollideB} has the same hash as {CollideA}; choose another name.",
            AnimEditing.AddEvent(file, v, 0, CollideB)
        );
        Assert.Equal(before, Bytes(file));
        Assert.Throws<ArgumentException>(() => AnimEditing.AddEvent(file, v, 0, "   "));
    }

    [Fact]
    public void RemoveEvent_DropsTheHash_KeepsTheName_AndIgnoresAnAbsentHash()
    {
        var (file, v) = Fixture(Frame(1));
        AnimEditing.AddEvent(file, v, 0, "step");
        AnimEditing.AddEvent(file, v, 0, "skid");
        byte[] before = Bytes(file);

        Assert.Null(AnimEditing.RemoveEvent(file, v, 0, KleiHash.Of("nothing")));
        Assert.Equal(before, Bytes(file));

        Assert.Null(AnimEditing.RemoveEvent(file, v, 0, KleiHash.Of("step")));

        Assert.Equal(new[] { KleiHash.Of("skid") }, v.Frames[0].Events);
        Assert.Equal(new[] { "arm", "head", "rig", "step", "skid" }, Names(file));
    }

    // --- bounds, names, matching ---

    [Fact]
    public void RecalculateBounds_RemeasuresEveryFrame_AndCountsTheUnmeasured()
    {
        var (_, v) = Fixture(Frame(1, El("arm")), Frame(5), Frame(9, El("tail"), El("arm")));

        int unmeasured = AnimEditing.RecalculateBounds(v, Symbols);

        Assert.Equal(1, unmeasured);
        Assert.Equal((3f, -2f, 16f, 16f), Box(v.Frames[0]));
        Assert.Equal((0f, 0f, 0f, 0f), Box(v.Frames[1]));
        Assert.Equal((9f, 0f, 10f, 10f), Box(v.Frames[2]));
    }

    [Fact]
    public void CheckNewName_RefusesOnlyADifferentStoredNameWithTheSameHash()
    {
        var file = new AnimFile();
        file.Names.Add("run_loop");
        file.Names.Add(CollideA);

        Assert.Null(AnimEditing.CheckNewName(file, "run_pre"));
        Assert.Null(AnimEditing.CheckNewName(file, "run_loop"));
        Assert.Null(AnimEditing.CheckNewName(file, "RUN_LOOP"));
        Assert.Null(AnimEditing.CheckNewName(file, "  run_pre  "));
        Assert.Equal(
            $"{CollideB} has the same hash as {CollideA}; choose another name.",
            AnimEditing.CheckNewName(file, CollideB)
        );
    }

    [Fact]
    public void MatchAcross_PairsTheKthOccurrenceOfASymbolAndLayer_InTheOrderOfFramesThenElements()
    {
        var (_, v) = Fixture(
            Frame(0, El("arm"), El("head"), El("arm")),
            Frame(1, El("head"), El("arm"), El("arm"), El("arm")),
            Frame(2, El("arm", layer: "other"), El("head"))
        );

        var matches = AnimEditing.MatchAcross(v, 0, [2, 1], [0, 1, 2]);

        Assert.Equal(new[] { (0, 2), (0, 1), (1, 2), (1, 0), (2, 1) }, matches);
    }
}
