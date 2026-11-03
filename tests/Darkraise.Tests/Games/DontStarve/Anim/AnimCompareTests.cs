namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public sealed class AnimCompareTests
{
    private static readonly AnimFile Names = Named("arm_lower", "hat", "tail", "leaf", "a", "b", "step", "footstep", "x");

    private static AnimFile Named(params string[] names)
    {
        var f = new AnimFile();
        foreach (string n in names)
            f.Names.Add(n);
        return f;
    }

    private static uint H(string s) => KleiHash.Of(s);

    private static AnimElement El(
        string symbol,
        float tx = 0,
        float ty = 0,
        float a = 1,
        float b = 0,
        float c = 0,
        float d = 1,
        uint frame = 0
    ) => new(H(symbol), frame, H(symbol), a, b, c, d, tx, ty, 0);

    private static AnimFrame Frame(params AnimElement[] elements)
    {
        var f = new AnimFrame();
        f.Elements.AddRange(elements);
        return f;
    }

    private static string[] Texts(IReadOnlyList<AnimDiffLine> lines) => lines.Select(l => l.Text).ToArray();

    [Fact]
    public void Diff_OfAFrameWithItself_IsEmpty()
    {
        var frame = Frame(El("arm_lower", 3, 4), El("hat"), El("hat", 5, 5));
        frame.Events.Add(H("step"));

        Assert.Empty(AnimCompare.Diff(Names, frame, frame, 0.01f));
    }

    [Fact]
    public void Diff_ListsMovedAndRotated_WithTheSpecsWording()
    {
        float r = (float)(4 * Math.PI / 180);
        var left = Frame(El("arm_lower"));
        var right = Frame(El("arm_lower", 12, 3.5f, a: MathF.Cos(r), b: MathF.Sin(r), c: -MathF.Sin(r), d: MathF.Cos(r)));

        var line = Assert.Single(AnimCompare.Diff(Names, left, right, 0.01f));

        Assert.Equal("arm_lower: moved 12.0, 3.5; rotated 4.0°", line.Text);
        Assert.Equal(AnimDiffKind.Changed, line.Kind);
        Assert.Equal(0, line.LeftElement);
    }

    [Fact]
    public void Diff_ListsElementsOnOneSideOnly_RemovedFirstThenAdded()
    {
        var left = Frame(El("hat"), El("arm_lower"));
        var right = Frame(El("arm_lower"), El("tail"));

        var lines = AnimCompare.Diff(Names, left, right, 0.01f);

        Assert.Equal(["hat: only on the left", "tail: only on the right"], Texts(lines));
        Assert.Equal(new[] { AnimDiffKind.Removed, AnimDiffKind.Added }, lines.Select(l => l.Kind));
        Assert.Equal(new int?[] { 0, null }, lines.Select(l => l.LeftElement));
    }

    [Fact]
    public void Diff_PairsRepeatedElementsByOccurrence()
    {
        var left = Frame(El("leaf", 0), El("leaf", 10));
        var right = Frame(El("leaf", 0), El("leaf", 15), El("leaf", 99));

        var lines = AnimCompare.Diff(Names, left, right, 0.01f);

        Assert.Equal(["leaf: moved 5.0, 0.0", "leaf: only on the right"], Texts(lines));
        Assert.Equal(new int?[] { 1, null }, lines.Select(l => l.LeftElement));
    }

    [Theory]
    [InlineData(0.005f, 0)]
    [InlineData(0.5f, 1)]
    public void Diff_IgnoresValuesWithinTheTolerance(float shift, int expectedLines)
    {
        var lines = AnimCompare.Diff(Names, Frame(El("x")), Frame(El("x", shift)), 0.01f);

        Assert.Equal(expectedLines, lines.Count);
    }

    [Fact]
    public void Diff_ReportsScaleSkewAndSymbolFrameChanges()
    {
        var left = Frame(El("x"));
        var right = Frame(El("x", a: 2, d: 3, c: 1.1547005f, frame: 4));

        var line = Assert.Single(AnimCompare.Diff(Names, left, right, 0.01f));

        Assert.Equal("x: scaled 1.00, 2.00; skewed 30.0°; symbol frame 0 to 4", line.Text);
    }

    [Fact]
    public void Diff_ComparesTheRawMatrix_WhenEitherSideCannotBeSplit()
    {
        var zero = Frame(El("x", a: 0, d: 0));
        var identity = Frame(El("x"));

        Assert.Equal(["x: matrix changed"], Texts(AnimCompare.Diff(Names, zero, identity, 0.01f)));
        Assert.Empty(AnimCompare.Diff(Names, zero, Frame(El("x", a: 0, d: 0)), 0.01f));
    }

    [Fact]
    public void Diff_ReportsAChangeOfDrawOrderAmongTheMatchedElements()
    {
        var left = Frame(El("a", frame: 0), El("b"));
        var right = Frame(El("b"), El("a", frame: 2));

        var lines = AnimCompare.Diff(Names, left, right, 0.01f);

        Assert.Equal(["a: symbol frame 0 to 2; draw order 1 to 2", "b: draw order 2 to 1"], Texts(lines));
    }

    [Fact]
    public void Diff_ListsEventsAddedAndRemoved_ByNameOrHex()
    {
        var left = Frame();
        left.Events.Add(H("step"));
        var right = Frame();
        right.Events.AddRange([H("step"), H("footstep"), 0x1A2B3C4Du]);

        var added = AnimCompare.Diff(Names, left, right, 0.01f);
        var removed = AnimCompare.Diff(Names, right, left, 0.01f);

        Assert.Equal(["Events: footstep added", "Events: 0x1A2B3C4D added"], Texts(added));
        Assert.Equal(["Events: footstep removed", "Events: 0x1A2B3C4D removed"], Texts(removed));
        Assert.All(added.Concat(removed), l => Assert.Equal((AnimDiffKind.Events, (int?)null), (l.Kind, l.LeftElement)));
    }

    [Fact]
    public void Diff_ReportsTheBoundsChange()
    {
        var left = Frame();
        (left.X, left.Y, left.Width, left.Height) = (0, 0, 40, 60);
        var wider = Frame();
        (wider.X, wider.Y, wider.Width, wider.Height) = (0, 0, 44, 60);
        var mixed = Frame();
        (mixed.X, mixed.Y, mixed.Width, mixed.Height) = (3, -2, 44, 55);

        Assert.Equal(["Bounds: 4 wider"], Texts(AnimCompare.Diff(Names, left, wider, 0.01f)));
        var line = Assert.Single(AnimCompare.Diff(Names, left, mixed, 0.01f));
        Assert.Equal("Bounds: 4 wider; 5 shorter; moved 3, -2", line.Text);
        Assert.Equal((AnimDiffKind.Bounds, (int?)null), (line.Kind, line.LeftElement));
    }

    [Fact]
    public void Diff_ShowsASymbolNoTableNamesAsHex()
    {
        var left = Frame(new AnimElement(0x1A2B3C4Du, 0, 0, 1, 0, 0, 1, 0, 0, 0));

        Assert.Equal(["0x1A2B3C4D: only on the left"], Texts(AnimCompare.Diff(Names, left, Frame(), 0.01f)));
    }

    [Fact]
    public void Diff_PrintsATinyNegativeMoveAsZero_AndKeepsTheSignOfARealOne()
    {
        var line = Assert.Single(AnimCompare.Diff(Names, Frame(El("x")), Frame(El("x", -5, -0.001f)), 0.01f));

        Assert.Equal("x: moved -5.0, 0.0", line.Text);
    }

    [Fact]
    public void Diff_PrintsATinyNegativeTurnOrSkewAsZero()
    {
        float r = (float)(-0.03 * Math.PI / 180);
        var turned = El("a", a: MathF.Cos(r), b: MathF.Sin(r), c: -MathF.Sin(r), d: MathF.Cos(r));
        var skewed = El("b", c: MathF.Tan(r));

        var lines = AnimCompare.Diff(Names, Frame(El("a"), El("b")), Frame(turned, skewed), 0.01f);

        Assert.Equal(["a: rotated 0.0°", "b: skewed 0.0°"], Texts(lines));
    }

    [Fact]
    public void Diff_PrintsATinyNegativeScaleChangeAsZero()
    {
        var line = Assert.Single(AnimCompare.Diff(Names, Frame(El("x")), Frame(El("x", a: 1.5f, d: 0.996f)), 0.01f));

        Assert.Equal("x: scaled 0.50, 0.00", line.Text);
    }

    [Fact]
    public void Diff_PrintsATinyNegativeBoundsMoveAsZero()
    {
        var left = Frame();
        var right = Frame();
        (right.X, right.Y) = (3, -0.001f);

        var line = Assert.Single(AnimCompare.Diff(Names, left, right, 0.01f));

        Assert.Equal("Bounds: moved 3, 0", line.Text);
    }
}
