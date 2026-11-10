namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;

public class ScmlBakerTests
{
    private static ScmlBakeResult BakeRule(string rule) => ScmlBakeKit.Bake(ScmlBakeKit.Project(ScmlBakeKit.Rule(rule)));

    private static List<AnimFrame> Frames(string rule) => BakeRule(rule).Anim.Animations[0].Frames;

    private static AnimElement Only(AnimFrame frame) => Assert.Single(frame.Elements);

    [Fact]
    public void Animations_ShorterThanOneFrameOrWithoutATimelineAreSkipped_BoneTimelinesCount()
    {
        string xml = ScmlBakeKit.Project(
            ScmlBakeKit.AnimationXml(0, "short", 25, [new("a", [(0, ScmlBakeKit.Obj())])])
                + ScmlBakeKit.AnimationXml(1, "empty", 100, [])
                + ScmlBakeKit.AnimationXml(2, "ok", 100, [new("a", [(0, ScmlBakeKit.Obj())])])
                + ScmlBakeKit.AnimationXml(3, "bones", 100, [new("root", [(0, ScmlBakeKit.BoneKey())], Bone: true)])
        );

        var r = ScmlBakeKit.Bake(xml);

        Assert.Equal(new[] { "ok", "bones" }, r.Anim.Animations.Select(a => a.Name));
        Assert.Equal(new[] { 4, 4 }, r.Anim.Animations.Select(a => a.Frames.Count));
        Assert.All(r.Anim.Animations[1].Frames, f => Assert.Empty(f.Elements));
        Assert.Null(r.Restore);
    }

    [Fact]
    public void Animations_AreNamedFacedAndBankedLikeKleisBuildScript_AndSampledEvery25Ms()
    {
        string xml = ScmlBakeKit.Project(ScmlBakeKit.Rule("face_side") + ScmlBakeKit.Rule("frames110"), entity: "wilson");

        var r = ScmlBakeKit.Bake(xml);

        var side = r.Anim.Animations.Single(a => a.Name == "face");
        Assert.Equal(AnimFacing.Left | AnimFacing.Right, side.Facing);
        Assert.Equal(KleiHash.Of("wilson"), side.BankHash);
        Assert.True(r.Anim.Names.TryGetName(side.BankHash, out string bank));
        Assert.Equal("wilson", bank);
        Assert.Equal(40f, side.FrameRate);
        Assert.Equal(4, side.Frames.Count);
        var long110 = r.Anim.Animations.Single(a => a.Name == "frames110");
        Assert.Equal(
            AnimFacing.Right
                | AnimFacing.Up
                | AnimFacing.Left
                | AnimFacing.Down
                | AnimFacing.UpRight
                | AnimFacing.UpLeft
                | AnimFacing.DownRight
                | AnimFacing.DownLeft,
            long110.Facing
        );
        Assert.Equal(4, long110.Frames.Count); // floor(110 / 25)
    }

    [Theory]
    [InlineData("gap_noloop", "ab,ab,ab,ab,b,b,b,b")]
    [InlineData("gap_loop", "ab,ab,ab,ab,ab,ab,ab,ab")]
    [InlineData("zero_only", "c,c,,")]
    [InlineData("mixed_ids", "ab,ab,ab,ab,b,b")]
    [InlineData("first_forced", "d,d,d,d,d")]
    [InlineData("alpha", "h,h,hr,hr")]
    public void Sampling_PresenceFollowsKleisKeyRules(string rule, string expected)
    {
        var r = BakeRule(rule);

        Assert.Equal(expected, ScmlBakeKit.Presence(r.Anim.Animations[0], r.Anim));
    }

    [Fact]
    public void Sampling_BlendsPositionScaleAndAlphaLinearly_AndFlipsY()
    {
        var frames = Frames("tween");

        Assert.Equal(4, frames.Count);
        ScmlBakeKit.AssertMatrix(Only(frames[0]), 1, 0, 0, 1, 0, 0);
        ScmlBakeKit.AssertMatrix(Only(frames[1]), 1.5f, 0, 0, 1, 25, 10);
        ScmlBakeKit.AssertMatrix(Only(frames[2]), 2, 0, 0, 1, 50, 20);
        ScmlBakeKit.AssertMatrix(Only(frames[3]), 2.5f, 0, 0, 1, 75, 30);
    }

    [Theory]
    [InlineData("loop_blend", new float[] { 0, 50, 100, 50 })]
    [InlineData("loop_off", new float[] { 0, 50, 100, 100 })]
    public void Sampling_ALoopingAnimationBlendsItsLastKeyTowardKeyZeroAtTheAnimationLength(string rule, float[] x)
    {
        var frames = Frames(rule);

        for (int f = 0; f < x.Length; f++)
            ScmlBakeKit.AssertMatrix(Only(frames[f]), 1, 0, 0, 1, x[f], 0);
    }

    [Fact]
    public void Sampling_BlendsAnglesAlongTheShorterArc()
    {
        var arc = Frames("arc");
        var rot = Frames("rot");

        ScmlBakeKit.AssertMatrix(Only(arc[0]), 0.98481f, 0.17365f, -0.17365f, 0.98481f, 0, 0); // 350 degrees
        ScmlBakeKit.AssertMatrix(Only(arc[2]), 1, 0, 0, 1, 0, 0); // halfway to 10 across 0, not through 180
        ScmlBakeKit.AssertMatrix(Only(arc[3]), 0.99619f, -0.08716f, 0.08716f, 0.99619f, 0, 0); // 5 degrees
        ScmlBakeKit.AssertMatrix(Only(rot[2]), 0.70711f, -0.70711f, 0.70711f, 0.70711f, 0, 0); // 45 degrees
    }

    [Fact]
    public void Matrix_IsTranslateRotateScaleThenMinusPivotTimesSize()
    {
        // pivot (0, 1) against the file's (0.5, 0.5) gives the adjusted pivot (-0.5, 0.5); 10 x 20 pixels, angle 90, scale (2, 3), at (10, 20).
        var e = Only(Frames("matrix")[0]);

        ScmlBakeKit.AssertMatrix(e, 0, -2, 3, 0, 40, -30);
    }

    [Fact]
    public void Pivots_AFileSwitchWithoutKeyPivotsMovesTheElementByThePivotDifference()
    {
        var frames = Frames("switch");

        Assert.Equal(5, frames.Count);
        Assert.Equal(0u, Only(frames[0]).SymbolFrame);
        ScmlBakeKit.AssertMatrix(Only(frames[0]), 1, 0, 0, 1, 0, 0);
        ScmlBakeKit.AssertMatrix(Only(frames[1]), 1, 0, 0, 1, -1.25f, -2.5f);
        ScmlBakeKit.AssertMatrix(Only(frames[3]), 1, 0, 0, 1, -3.75f, -7.5f);
        Assert.Equal(1u, Only(frames[4]).SymbolFrame);
        ScmlBakeKit.AssertMatrix(Only(frames[4]), 1, 0, 0, 1, -15, -20);
    }

    [Fact]
    public void Order_ElementsSortByZDescendingThenTimelineIndex_AndGetKleisDepth()
    {
        var r = BakeRule("order");
        var frame = r.Anim.Animations[0].Frames[0];

        string[] layers = frame.Elements.Select(e => r.Anim.Names.TryGetName(e.LayerHash, out string n) ? n : "?").ToArray();

        Assert.Equal(new[] { "ha", "0leg", "", "plain", "leg", "y" }, layers);
        for (int i = 0; i < 6; i++)
            Assert.Equal((float)(i / 6.0 * 10 - 5), frame.Elements[i].Z, 1e-5f);
    }

    private const string ArmFolders = """
	<folder id="4" name="/arm">
		<file id="0" name="arm/arm-0.png" width="10" height="20" pivot_x="0.5" pivot_y="0.5" />
		<file id="2" name="arm/arm-2.png" width="30" height="40" pivot_x="0" pivot_y="1" />
		<file id="5" name="arm/gone(missing).png" width="2" height="2" pivot_x="0" pivot_y="0" />
	</folder>
	<folder id="2">
		<file id="0" name="s2/s2-0.png" width="6" height="8" pivot_x="0.5" pivot_y="0.5" />
	</folder>
""";

    [Fact]
    public void Symbols_AreNamedByFolderNumberedByFileIdAndPivotedLikeKlei()
    {
        string xml = ScmlBakeKit.Project(
            ScmlBakeKit.AnimationXml(0, "walk", 100, [new("t", [(0, ScmlBakeKit.Obj(folder: 4))])]),
            ArmFolders
        );

        var r = ScmlBakeKit.Bake(xml);

        Assert.Equal(new[] { "symbol2", "arm" }, r.Symbols.Select(s => s.Name));
        Assert.Equal(new[] { new ComposeFrame(0, 1, 0f, 0f, "s2/s2-0.png") }, r.Symbols[0].Frames);
        Assert.Equal(
            new[]
            {
                new ComposeFrame(0, 1, 0f, 0f, "arm/arm-0.png"),
                new ComposeFrame(2, 1, 15f, 20f, "arm/arm-2.png"),
                new ComposeFrame(5, 1, 1f, -1f, "arm/gone(missing).png"), // a "(missing)" file is kept, as Klei keeps it
            },
            r.Symbols[1].Frames
        );
    }

    [Theory]
    [InlineData("walk", 1u)]
    [InlineData("BUILD_FOO|walk", 10u)]
    [InlineData("walk|BUILD_ARM", 10u)]
    [InlineData("BUILD_PLAYER|BUILD_X", 1u)]
    [InlineData("BUILD_X|BUILD_PLAYER", 10u)]
    public void Symbols_DurationIs10ForEveryFrameWhenTheFirstBuildAnimationIsNotBuildPlayer(string animations, uint expected)
    {
        string xml = ScmlBakeKit.Project(
            string.Concat(
                animations
                    .Split('|')
                    .Select((n, i) => ScmlBakeKit.AnimationXml(i, n, 100, [new("t", [(0, ScmlBakeKit.Obj(folder: 4))])]))
            ),
            ArmFolders
        );

        var r = ScmlBakeKit.Bake(xml);

        Assert.All(r.Symbols.SelectMany(s => s.Frames), f => Assert.Equal(expected, f.Duration));
    }

    [Fact]
    public void Folders_SharingAnImageBaseName_WarnThatKleiUsesOneImage()
    {
        string folders =
            "\t<folder id=\"0\" name=\"face\">\n\t\t<file id=\"0\" name=\"face/a.png\" width=\"4\" height=\"4\" pivot_x=\"0.5\" pivot_y=\"0.5\" />\n\t</folder>\n"
            + "\t<folder id=\"1\" name=\"hair\">\n\t\t<file id=\"0\" name=\"hair/a.png\" width=\"4\" height=\"4\" pivot_x=\"0.5\" pivot_y=\"0.5\" />\n\t</folder>";

        var r = ScmlBakeKit.Bake(
            ScmlBakeKit.Project(ScmlBakeKit.AnimationXml(0, "idle", 100, [new("t", [(0, ScmlBakeKit.Obj())])]), folders)
        );

        Assert.Equal(
            new[] { "face/a.png and hair/a.png share a file name; Klei's compiler uses one image for both." },
            r.Warnings
        );
    }

    [Theory]
    [InlineData("jpg", "herta.scml names face/face-3.jpg; Klei's compiler reads only PNG images.")]
    [InlineData("animation", "herta.scml names an animation 'прыжок'; Klei's compiler accepts only ASCII names.")]
    [InlineData("symbol", "herta.scml names a symbol 'эмблема'; Klei's compiler accepts only ASCII names.")]
    [InlineData("entity", "herta.scml names an entity 'герой'; Klei's compiler accepts only ASCII names.")]
    [InlineData("layer", "herta.scml names a layer 'рука'; Klei's compiler accepts only ASCII names.")]
    public void Bake_RefusesWhatKleisCompilerCannotRead(string kind, string expected)
    {
        string folder =
            kind == "jpg" ? "face"
            : kind == "symbol" ? "эмблема"
            : "box";
        string file = kind == "jpg" ? "face/face-3.jpg" : "box/box-0.png";
        string layer = kind == "layer" ? "рука" : "t";
        string animation = kind == "animation" ? "прыжок" : "idle";
        string entity = kind == "entity" ? "герой" : "ent";
        string folders =
            $"\t<folder id=\"0\" name=\"{folder}\">\n\t\t<file id=\"0\" name=\"{file}\" width=\"10\" height=\"20\" pivot_x=\"0.5\" pivot_y=\"0.5\" />\n\t</folder>";
        string xml = ScmlBakeKit.Project(
            ScmlBakeKit.AnimationXml(0, animation, 100, [new(layer, [(0, ScmlBakeKit.Obj())])]),
            folders,
            entity
        );

        var ex = Assert.Throws<ScmlFormatException>(() => ScmlBakeKit.Bake(xml, "herta"));

        Assert.Equal(expected, ex.Message);
    }

    [Fact]
    public void Bake_RefusesMoreThan100000Frames_BeforeBaking()
    {
        string xml = ScmlBakeKit.Project(ScmlBakeKit.AnimationXml(0, "long", 25 * 100_001, [new("t", [(0, ScmlBakeKit.Obj())])]));

        var ex = Assert.Throws<ScmlFormatException>(() => ScmlBakeKit.Bake(xml, "herta"));

        Assert.Equal("herta.scml has 100,001 frames; the most a project may have is 100,000.", ex.Message);
    }

    [Fact]
    public void Bake_RefusesMoreThan4000000Elements_BeforeBaking()
    {
        var timelines = Enumerable.Range(0, 2001).Select(i => new ScmlBakeKit.Tl("t" + i, [(0, ScmlBakeKit.Obj())])).ToArray();
        string xml = ScmlBakeKit.Project(ScmlBakeKit.AnimationXml(0, "wide", 50_000, timelines));

        var ex = Assert.Throws<ScmlFormatException>(() => ScmlBakeKit.Bake(xml, "herta"));

        Assert.Equal("herta.scml would make 4,002,000 elements; the most a project may have is 4,000,000.", ex.Message);
    }

    [Fact]
    public void Bake_IteratesByIdAndKeepsTheFirstOfADuplicateId()
    {
        string o = ScmlBakeKit.Obj();
        string xml = ScmlBakeKit.Project(
            $"<animation id=\"3\" name=\"second\" length=\"100\"><mainline><key id=\"0\" time=\"0\"><object_ref id=\"0\" timeline=\"0\" key=\"0\" z_index=\"0\" /></key></mainline><timeline id=\"0\" name=\"b\"><key id=\"0\" time=\"0\" spin=\"1\">{o}</key></timeline></animation>"
                + "<animation id=\"1\" name=\"first\" length=\"100\"><mainline><key id=\"0\" time=\"0\"><object_ref id=\"1\" timeline=\"1\" key=\"0\" z_index=\"0\" /><object_ref id=\"0\" timeline=\"0\" key=\"0\" z_index=\"0\" /></key></mainline>"
                + $"<timeline id=\"1\" name=\"y\"><key id=\"0\" time=\"0\" spin=\"1\">{o}</key></timeline><timeline id=\"0\" name=\"x\"><key id=\"0\" time=\"0\" spin=\"1\">{o}</key></timeline><timeline id=\"0\" name=\"z\"><key id=\"0\" time=\"0\" spin=\"1\">{o}</key></timeline></animation>"
                + "<animation id=\"1\" name=\"dup\" length=\"100\" />"
        );

        var r = ScmlBakeKit.Bake(xml);

        Assert.Equal(new[] { "first", "second" }, r.Anim.Animations.Select(a => a.Name));
        Assert.Equal("xy,xy,xy,xy", ScmlBakeKit.Presence(r.Anim.Animations[0], r.Anim));
    }

    [Fact]
    public void Bake_ObservesCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var project = ScmlBakeKit.Parse(ScmlBakeKit.Project(ScmlBakeKit.Rule("tween")));

        Assert.ThrowsAny<OperationCanceledException>(() => ScmlBaker.Bake(project, "t", null, cts.Token));
    }
}
