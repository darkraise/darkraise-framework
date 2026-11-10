namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using static Darkraise.Tests.Games.DontStarve.Anim.AnimEditingKit;

public class AnimCropTests
{
    private static (AnimFile Doc, Animation V) Seven()
    {
        var doc = new AnimFile();
        var v = Add(
            doc,
            "idle",
            "rig",
            AnimFacing.Right,
            Enumerable.Range(0, 7).Select(i => Frame(i, El("arm", tx: i))).ToArray()
        );
        v.FrameRate = 24;
        v.Frames[3].Events.Add(KleiHash.Of("step"));
        return (doc, v);
    }

    private static void AssertRefused(
        string reason,
        AnimFile doc,
        Animation v,
        IReadOnlyList<CropSegment> segments,
        bool deleteOriginal
    )
    {
        byte[] before = Bytes(doc);
        Assert.Equal(reason, AnimCrop.Run(doc, v, segments, deleteOriginal, out var created));
        Assert.Empty(created);
        Assert.Equal(before, Bytes(doc));
    }

    [Fact]
    public void Segments_SplitBeforeEachPoint_AndNameThemWithTheAnimationsNameAndAnIndex()
    {
        var (_, v) = Seven();

        Assert.Equal(
            new[]
            {
                new CropSegment(0, 1, true, "idle_1"),
                new CropSegment(2, 4, true, "idle_2"),
                new CropSegment(5, 6, true, "idle_3"),
            },
            AnimCrop.Segments(v, [2, 5]).ToArray()
        );
        Assert.Equal(new[] { new CropSegment(0, 6, true, "idle_1") }, AnimCrop.Segments(v, []).ToArray());
    }

    [Theory]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 7 })]
    [InlineData(new[] { -1 })]
    [InlineData(new[] { 3, 3 })]
    [InlineData(new[] { 4, 2 })]
    public void Segments_RejectPointsOutsideOneToNMinusOneOrNotIncreasing(int[] points)
    {
        var (_, v) = Seven();

        Assert.ThrowsAny<ArgumentException>(() => AnimCrop.Segments(v, points));
    }

    [Fact]
    public void Run_MakesOneNewVariantPerKeptSegment_WithCopiedFramesAndKleiZ_AndKeepsTheOriginal()
    {
        var (doc, v) = Seven();

        Assert.Null(AnimCrop.Run(doc, v, AnimCrop.Segments(v, [2, 5]), false, out var created));

        Assert.Equal(4, doc.Animations.Count);
        Assert.Same(v, doc.Animations[0]);
        Assert.Equal(created, doc.Animations.Skip(1));
        Assert.Equal(new[] { "idle_1", "idle_2", "idle_3" }, created.Select(c => c.Name));
        Assert.Equal(new[] { 2, 3, 2 }, created.Select(c => c.Frames.Count));
        Assert.All(created, c => Assert.Equal((AnimFacing.Right, KleiHash.Of("rig"), 24f), (c.Facing, c.BankHash, c.FrameRate)));
        Assert.Equal(new[] { 2f, 3f, 4f }, created[1].Frames.Select(f => f.X));
        Assert.NotSame(v.Frames[3], created[1].Frames[1]);
        Assert.Equal(v.Frames[3].Events, created[1].Frames[1].Events);
        Assert.Equal(new[] { -5f }, Zs(created[1].Frames[0]));
        Assert.Equal(7, v.Frames.Count);
        Assert.Equal(new[] { StoredZ }, Zs(v.Frames[2]));
    }

    [Fact]
    public void Run_SkipsUntickedSegments_UsesTheEditedNames_AndCanDeleteTheOriginal()
    {
        var (doc, v) = Seven();
        var s = AnimCrop.Segments(v, [2, 5]);
        var edited = new[] { s[0] with { Name = "idle" }, s[1] with { Keep = false }, s[2] with { Name = " last " } };

        Assert.Null(AnimCrop.Run(doc, v, edited, true, out var created));

        Assert.DoesNotContain(v, doc.Animations);
        Assert.Equal(created, doc.Animations);
        Assert.Equal(new[] { "idle", "last" }, created.Select(c => c.Name));
        Assert.Equal(new[] { 2, 2 }, created.Select(c => c.Frames.Count));
    }

    [Fact]
    public void Run_RefusesASingleSegment()
    {
        var (doc, v) = Seven();

        AssertRefused("Add at least one split point.", doc, v, AnimCrop.Segments(v, []), false);
    }

    [Fact]
    public void Run_RefusesABlankName_AndANameThatCollidesWithTheOriginalOrAnotherVariantOrASegment()
    {
        var (doc, v) = Seven();
        var s = AnimCrop.Segments(v, [3]);

        AssertRefused("Enter an animation name.", doc, v, [s[0] with { Name = "  " }, s[1]], false);
        AssertRefused("idle already has a variant facing Right in bank rig.", doc, v, [s[0] with { Name = "idle" }, s[1]], false);
        AssertRefused(
            "A already has a variant facing Right in bank rig.",
            doc,
            v,
            [s[0] with { Name = "a" }, s[1] with { Name = "A" }],
            false
        );

        Add(doc, "idle_2", "rig", All, Frame(0));
        AssertRefused("idle_2 already has a variant facing Right in bank rig.", doc, v, s, false);
    }

    [Fact]
    public void Run_AllowsANameThatOnlyAVariantWithADisjointFacingHolds_AndIgnoresUntickedNames()
    {
        var (doc, v) = Seven();
        Add(doc, "idle_2", "rig", AnimFacing.Down, Frame(0));
        var s = AnimCrop.Segments(v, [3]);

        Assert.Null(AnimCrop.Run(doc, v, [s[0], s[1] with { Keep = false, Name = "idle" }], false, out var created));

        Assert.Equal(new[] { "idle_1" }, created.Select(c => c.Name));
    }

    [Fact]
    public void Run_RejectsSegmentsThatDoNotTileTheAnimation_OrKeepNone()
    {
        var (doc, v) = Seven();
        var s = AnimCrop.Segments(v, [3]);

        Assert.ThrowsAny<ArgumentException>(() => AnimCrop.Run(doc, v, [s[0], s[1] with { Start = 5 }], false, out _));
        Assert.ThrowsAny<ArgumentException>(() =>
            AnimCrop.Run(doc, v, [s[0] with { Keep = false }, s[1] with { Keep = false }], true, out _)
        );
        Assert.Contains(v, doc.Animations);
    }
}
