namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Globalization;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;

public sealed class AnimFollowTests
{
    private const float Tol = 1e-4f;
    private static readonly uint Hand = KleiHash.Of("hand");
    private static readonly uint Orb = KleiHash.Of("orb");
    private static readonly uint Body = KleiHash.Of("body");
    private static readonly uint LayerA = KleiHash.Of("hand_a");
    private static readonly uint LayerB = KleiHash.Of("hand_b");

    private sealed class NoPages : IAtlasPages
    {
        public KtexLevel? Page(int index) => null;
    }

    // Every named symbol is a 4 x 4 quad centred on its origin.
    private sealed class Source(params string[] names) : IAnimSymbolSource
    {
        private readonly Dictionary<uint, ResolvedSymbol> map = names
            .Select(n => AnimCompositorTests.Quad(n, 4, 4))
            .ToDictionary(q => q.Symbol.NameHash, q => new ResolvedSymbol(q.Build, q.Symbol, new NoPages(), "test"));

        public ResolvedSymbol? Resolve(uint symbolHash) => map.TryGetValue(symbolHash, out var r) ? r : null;
    }

    private static AnimElement El(
        uint symbol,
        float tx,
        float ty,
        float a = 1,
        float b = 0,
        float c = 0,
        float d = 1,
        uint layer = 0,
        float z = 0
    ) => new(symbol, 0, layer == 0 ? symbol : layer, a, b, c, d, tx, ty, z);

    private static Animation Add(AnimFile f, string name, params AnimElement[][] frames)
    {
        var v = new Animation
        {
            Name = name,
            Facing = (AnimFacing)255,
            BankHash = f.Names.Add("rig"),
            FrameRate = 30,
        };
        foreach (var elements in frames)
        {
            var frame = new AnimFrame
            {
                X = 1,
                Y = 2,
                Width = 3,
                Height = 4,
            };
            frame.Elements.AddRange(elements);
            v.Frames.Add(frame);
        }
        f.Animations.Add(v);
        return v;
    }

    private static FollowOptions Opts(
        Animation child,
        bool pos = true,
        bool rot = true,
        bool scale = true,
        float ox = 0,
        float oy = 0,
        bool front = true,
        FollowLength len = FollowLength.Keep,
        uint? layer = null
    ) => new(child, Hand, layer, pos, rot, scale, ox, oy, front, len);

    private static void Near(AnimElement e, float a, float b, float c, float d, float tx, float ty)
    {
        Assert.Equal(a, e.A, Tol);
        Assert.Equal(b, e.B, Tol);
        Assert.Equal(c, e.C, Tol);
        Assert.Equal(d, e.D, Tol);
        Assert.Equal(tx, e.Tx, Tol);
        Assert.Equal(ty, e.Ty, Tol);
    }

    [Fact]
    public void Run_AddsTheChildAsAnchorOffsetChild_InFrontOfTheAnchor_AndSkipsFramesWithoutOne()
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 10, 20, a: 0, b: 1, c: -1, d: 0), El(Body, 0, 0)], [El(Body, 0, 0, z: 0.123f)]);
        var child = Add(f, "spin", [El(Orb, 5, 0)], [El(Orb, 5, 0)]);
        var untouched = target.Frames[1].Elements[0];

        var result = AnimFollow.Run(f, target, Opts(child, ox: 3), null);

        Assert.Equal(new FollowResult(1, 1, 0, false), result);
        var elements = target.Frames[0].Elements;
        Assert.Equal(new[] { Orb, Hand, Body }, elements.Select(e => e.SymbolHash));
        Near(elements[0], 0, 1, -1, 0, 10, 28);
        for (int i = 0; i < 3; i++)
            Assert.Equal((float)((double)i / 3 * 10 - 5), elements[i].Z, 1e-5f);
        Assert.Equal((1f, 2f, 3f, 4f), (target.Frames[0].X, target.Frames[0].Y, target.Frames[0].Width, target.Frames[0].Height));
        Assert.Single(target.Frames[1].Elements);
        Assert.Equal(untouched, target.Frames[1].Elements[0]);
    }

    [Theory]
    [InlineData(true, "front,o1,o2,hand,back")]
    [InlineData(false, "front,hand,o1,o2,back")]
    public void Run_PutsTheChildElementsDirectlyInFrontOfOrBehindTheAnchor_InChildOrder(bool inFront, string expected)
    {
        string[] names = ["front", "hand", "back", "o1", "o2"];
        var f = new AnimFile();
        var target = Add(f, "walk", [El(KleiHash.Of("front"), 0, 0), El(Hand, 0, 0), El(KleiHash.Of("back"), 0, 0)]);
        var child = Add(f, "spin", [El(KleiHash.Of("o1"), 0, 0), El(KleiHash.Of("o2"), 0, 0)]);

        AnimFollow.Run(f, target, Opts(child, front: inFront), null);

        var order = target.Frames[0].Elements.Select(e => names.First(n => KleiHash.Of(n) == e.SymbolHash));
        Assert.Equal(expected, string.Join(",", order));
    }

    [Theory]
    [InlineData(true, true, true, 0f, 2f, -2f, 0f, 10f, 22f)]
    [InlineData(false, true, true, 0f, 2f, -2f, 0f, 0f, 2f)]
    [InlineData(true, false, true, 2f, 0f, 0f, 2f, 12f, 20f)]
    [InlineData(true, true, false, 0f, 1f, -1f, 0f, 10f, 21f)]
    [InlineData(false, false, false, 1f, 0f, 0f, 1f, 1f, 0f)]
    public void Run_ResetsTheComponentsWhoseInheritToggleIsOff(
        bool pos,
        bool rot,
        bool scale,
        float a,
        float b,
        float c,
        float d,
        float tx,
        float ty
    )
    {
        // The anchor is a 90 degree turn at scale 2, standing at (10, 20); the child is an identity element at (1, 0).
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 10, 20, a: 0, b: 2, c: -2, d: 0)]);
        var child = Add(f, "spin", [El(Orb, 1, 0)]);

        AnimFollow.Run(f, target, Opts(child, pos, rot, scale), null);

        Near(target.Frames[0].Elements.First(e => e.SymbolHash == Orb), a, b, c, d, tx, ty);
    }

    [Theory]
    [InlineData(true, 0.5773503f)]
    [InlineData(false, 0f)]
    public void Run_TiesSkewToTheScaleToggle(bool inheritScale, float expectedC)
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 0, 0, c: 0.5773503f)]);
        var child = Add(f, "spin", [El(Orb, 0, 0)]);

        AnimFollow.Run(f, target, Opts(child, scale: inheritScale), null);

        Near(target.Frames[0].Elements.First(e => e.SymbolHash == Orb), 1, 0, expectedC, 1, 0, 0);
    }

    [Fact]
    public void Run_GivesAnAnchorThatCannotBeSplitItsFullMatrix_AndSaysSo()
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 10, 20, a: 0, b: 0, c: 0, d: 0)]);
        var child = Add(f, "spin", [El(Orb, 1, 0)]);

        var result = AnimFollow.Run(f, target, Opts(child, pos: false, rot: false, scale: false, ox: 2, oy: 3), null);

        Assert.True(result!.DegenerateAnchor);
        Near(target.Frames[0].Elements.First(e => e.SymbolHash == Orb), 0, 0, 0, 0, 10, 20);
    }

    [Theory]
    [InlineData(FollowLength.Keep, "100,200,-,-")]
    [InlineData(FollowLength.LoopChild, "100,200,100,200")]
    [InlineData(FollowLength.StretchChild, "100,100,200,200")]
    public void Run_PicksTheChildFrameByTheLengthMode(FollowLength length, string expected)
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 0, 0)], [El(Hand, 0, 0)], [El(Hand, 0, 0)], [El(Hand, 0, 0)]);
        var child = Add(f, "spin", [El(Orb, 100, 0)], [El(Orb, 200, 0)]);

        AnimFollow.Run(f, target, Opts(child, len: length), null);

        var seen = target.Frames.Select(fr =>
            fr.Elements.Where(e => e.SymbolHash == Orb)
                .Select(e => e.Tx.ToString("0", CultureInfo.InvariantCulture))
                .FirstOrDefault()
            ?? "-"
        );
        Assert.Equal(expected, string.Join(",", seen));
    }

    [Fact]
    public void Run_UsesTheFirstElementWithTheAnchorLayerWhenOneIsGiven()
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 1, 0, layer: LayerA), El(Hand, 50, 0, layer: LayerB)]);
        var child = Add(f, "spin", [El(Orb, 0, 0)]);
        var again = Add(f, "again", [El(Hand, 1, 0, layer: LayerA), El(Hand, 50, 0, layer: LayerB)]);

        AnimFollow.Run(f, target, Opts(child, layer: LayerB), null);
        AnimFollow.Run(f, again, Opts(child), null);

        Assert.Equal(50f, target.Frames[0].Elements.First(e => e.SymbolHash == Orb).Tx, Tol);
        Assert.Equal(1f, again.Frames[0].Elements.First(e => e.SymbolHash == Orb).Tx, Tol);
        Assert.Equal(1, target.Frames[0].Elements.FindIndex(e => e.SymbolHash == Orb));
    }

    [Fact]
    public void Run_MeasuresTheTouchedFrameBounds_WhenEverySymbolResolves()
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 10, 20)]);
        var child = Add(f, "spin", [El(Orb, 0, 0)]);

        var result = AnimFollow.Run(f, target, Opts(child, ox: 3), new Source("hand", "orb"));

        Assert.Equal(0, result!.Unresolved);
        var frame = target.Frames[0];
        Assert.Equal(11.5f, frame.X, Tol);
        Assert.Equal(20f, frame.Y, Tol);
        Assert.Equal(7f, frame.Width, Tol);
        Assert.Equal(4f, frame.Height, Tol);
    }

    [Fact]
    public void Run_AddsAnUnresolvedChildSymbolAnyway_CountsEachAddedElement_AndKeepsTheStoredBounds()
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 10, 20)]);
        var child = Add(f, "spin", [El(Orb, 0, 0), El(Orb, 5, 0)]);

        var result = AnimFollow.Run(f, target, Opts(child), new Source("hand"));

        Assert.Equal(new FollowResult(2, 1, 2, false), result);
        Assert.Equal(3, target.Frames[0].Elements.Count);
        var frame = target.Frames[0];
        Assert.Equal((1f, 2f, 3f, 4f), (frame.X, frame.Y, frame.Width, frame.Height));
    }

    [Fact]
    public void Run_LeavesTheChildAnimationUnchanged()
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 10, 20)], [El(Hand, 11, 20)]);
        var child = Add(f, "spin", [El(Orb, 5, 0, z: 0.25f)], [El(Orb, 6, 0, z: 0.5f)]);
        var before = child.Frames.Select(fr => (fr.X, fr.Y, fr.Width, fr.Height, Elements: fr.Elements.ToList())).ToList();

        AnimFollow.Run(f, target, Opts(child, len: FollowLength.LoopChild), null);

        Assert.Equal(before.Count, child.Frames.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Equal(before[i].Elements, child.Frames[i].Elements);
            Assert.Equal(
                (before[i].X, before[i].Y, before[i].Width, before[i].Height),
                (child.Frames[i].X, child.Frames[i].Y, child.Frames[i].Width, child.Frames[i].Height)
            );
        }
    }

    [Fact]
    public void Run_ReturnsNullAndChangesNothing_WhenTheChildIsTheTargetHasNoFramesOrIsNotInTheFile()
    {
        var f = new AnimFile();
        var target = Add(f, "walk", [El(Hand, 10, 20)]);
        var empty = Add(f, "empty");
        var emptyTarget = Add(f, "bare");
        var stranger = new Animation
        {
            Name = "stranger",
            BankHash = target.BankHash,
            FrameRate = 30,
        };
        stranger.Frames.Add(new AnimFrame());
        byte[] before = AnimBinary.Write(f);

        Assert.Null(AnimFollow.Run(f, target, Opts(target), null));
        Assert.Null(AnimFollow.Run(f, target, Opts(empty), null));
        Assert.Null(AnimFollow.Run(f, emptyTarget, Opts(target), null));
        Assert.Null(AnimFollow.Run(f, target, Opts(stranger), null));

        Assert.Equal(before, AnimBinary.Write(f));
    }
}
