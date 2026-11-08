namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Security.Cryptography;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlExportKit;

public sealed class ScmlExportPlanTests
{
    private static Animation[] Rep(string name, AnimFacing facing, float rate, int frames) =>
        [Variant(name, facing, rate, [.. Enumerable.Range(0, frames).Select(_ => Frame(El("arm", "front", 0)))])];

    private static void Near(double expected, double actual) =>
        Assert.True(Math.Abs(expected - actual) < 1e-4, $"expected {expected}, got {actual}");

    private static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    [Fact]
    public void Plan_WritesAFolderForEverySymbolOfTheMainBuildAndTheReferencedSwapSymbols()
    {
        var kit = new ScmlExportKit();

        var plan = kit.Plan([Variant("idle", AnimFacing.Down, 30, Frame(El("arm", "front", 0), El("wing", "back", 0)))]);

        var folders = plan.Project.Folders;
        Assert.Equal(new[] { "arm", "head", "slab", "flat", "ghost", "wing" }, folders.Select(f => f.Name).ToArray());
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, folders.Select(f => f.Id).ToArray());
        Assert.Equal("b5", plan.Project.GeneratorVersion);

        var arm = folders[0].Files;
        Assert.Equal(new[] { 0, 1 }, arm.Select(f => f.Id).ToArray());
        Assert.Equal(new[] { "arm/arm-0.png", "arm/arm-1.png" }, arm.Select(f => f.Name).ToArray());
        Assert.Equal((16, 16, 0.3125f, 0.375f), (arm[0].Width, arm[0].Height, arm[0].PivotX, arm[0].PivotY));
        Assert.Equal((16, 16, 0.5f, 0.5f), (arm[1].Width, arm[1].Height, arm[1].PivotX, arm[1].PivotY));
        var slab = folders[2].Files;
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, slab.Select(f => f.Id).ToArray());
        Assert.Equal(
            new[]
            {
                "slab/slab-0.png",
                "slab/slab-1.png",
                "slab/slab-2.png",
                "slab/slab-3.png",
                "slab/slab-4.png",
                "slab/slab-5.png",
            },
            slab.Select(f => f.Name).ToArray()
        );
        Assert.All(
            slab.Take(3),
            f => Assert.Equal((8, 8, slab[0].PivotX, slab[0].PivotY), (f.Width, f.Height, f.PivotX, f.PivotY))
        );
        Assert.All(slab.Skip(3).Take(2), f => Assert.Equal((1, 1, 0.5f, 0.5f), (f.Width, f.Height, f.PivotX, f.PivotY)));
        Assert.Contains(new ScmlExportImage("slab/slab-2.png", KleiHash.Of("slab"), 0), plan.Images);
        Assert.Contains(new ScmlExportImage("slab/slab-4.png", KleiHash.Of("slab"), 4), plan.Images);
        var flat = folders[3].Files.Single();
        Assert.Equal((0, 8, 0.5f, 0.5f), (flat.Width, flat.Height, flat.PivotX, flat.PivotY));

        Assert.Equal(folders.Sum(f => f.Files.Count), plan.Images.Count);
        Assert.Contains(new ScmlExportImage("wing/wing-0.png", KleiHash.Of("wing"), 0), plan.Images);
        Assert.Contains(new ScmlExportImage("arm/arm-1.png", KleiHash.Of("arm"), 1), plan.Images);
    }

    [Fact]
    public void Plan_NamesAnimationsWithFacingSuffixesAndSetsLengthsAndIntervals()
    {
        var kit = new ScmlExportKit();
        var variants = new[]
        {
            Rep("idle", AnimFacing.Down, 30, 3)[0],
            Rep("idle", AnimFacing.Up, 40, 2)[0],
            Rep("idle", (AnimFacing)255, 40, 1)[0],
            Rep("idle", AnimFacing.Left | AnimFacing.Right, 60, 3)[0],
            Rep("idle", AnimFacing.Up | AnimFacing.Left, 30, 1)[0],
            Rep("idle", AnimFacing.Down, 30, 1)[0],
        };

        var plan = kit.Plan(variants);

        var entity = Assert.Single(plan.Project.Entities);
        Assert.Equal("ent", entity.Name);
        var animations = entity.Animations;
        Assert.Equal(
            new[] { "idle_down", "idle_up", "idle", "idle_side", "idle_f6", "idle_down_2" },
            animations.Select(a => a.Name).ToArray()
        );
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, animations.Select(a => a.Id).ToArray());
        Assert.Equal(new int?[] { 33, 25, 25, 17, 33, 33 }, animations.Select(a => a.Interval).ToArray());
        Assert.Equal(new[] { 101, 51, 26, 76, 26, 26 }, animations.Select(a => a.Length).ToArray());
        Assert.All(animations, a => Assert.False(a.Looping));
        Assert.Equal(new[] { 0, 34, 67 }, animations[0].Mainline.Select(m => m.Time).ToArray());
        Assert.Equal(new[] { 0, 17, 34 }, animations[3].Mainline.Select(m => m.Time).ToArray());

        Assert.Equal(("idle", AnimFacing.Down), ScmlLayerNames.Facing("idle_down"));
        Assert.Equal(("idle", AnimFacing.Left | AnimFacing.Right), ScmlLayerNames.Facing("idle_side"));
        Assert.Equal(("idle", (AnimFacing)255), ScmlLayerNames.Facing("idle"));
        Assert.Equal(1, plan.Losses.DuplicateNames);
        Assert.Equal(1, plan.Losses.UnmappedFacings);
    }

    [Fact]
    public void Runs_SplitTracksByOccurrenceAndByGaps()
    {
        var v = Variant(
            "gap",
            AnimFacing.Down,
            40,
            Frame(El("arm", "front", 0), El("arm", "front", 0), El("head", "back", 0)),
            Frame(El("arm", "front", 0), El("head", "back", 0)),
            Frame(El("head", "back", 0)),
            Frame(El("arm", "front", 0), El("head", "back", 0))
        );
        uint arm = KleiHash.Of("arm"),
            head = KleiHash.Of("head"),
            front = KleiHash.Of("front"),
            back = KleiHash.Of("back");

        var runs = ScmlTracks.Runs(v);

        Assert.Equal(
            new[]
            {
                new ScmlTrackRun(new ScmlTrackKey(arm, front, 0), 1, 0, 1),
                new ScmlTrackRun(new ScmlTrackKey(arm, front, 1), 1, 0, 0),
                new ScmlTrackRun(new ScmlTrackKey(head, back, 0), 1, 0, 3),
                new ScmlTrackRun(new ScmlTrackKey(arm, front, 0), 2, 3, 3),
            },
            runs.ToArray()
        );

        var undrawn = ScmlTracks.Runs(v, el => el.SymbolHash != head);
        Assert.DoesNotContain(undrawn, r => r.Key.Symbol == head);
    }

    [Fact]
    public void Plan_SplitsGapsAndAddsClosingAndLeadInKeys()
    {
        var kit = new ScmlExportKit();
        var v = Variant(
            "gap",
            AnimFacing.Down,
            40,
            Frame(El("arm", "front", 0), El("head", "back", 0)),
            Frame(El("arm", "front", 0, tx: 10), El("head", "back", 0)),
            Frame(El("head", "back", 0)),
            Frame(El("arm", "front", 0, tx: 30), El("head", "back", 0))
        );

        var animation = kit.Plan([v]).Project.Entities.Single().Animations.Single();

        Assert.Equal(101, animation.Length);
        Assert.Equal(new[] { "front_0_arm", "back_0_head", "front_0_arm_r2" }, animation.Timelines.Select(t => t.Name).ToArray());
        Assert.Equal(new[] { 0, 1, 2 }, animation.Timelines.Select(t => t.Id).ToArray());
        static (int, int, float, float?) K(ScmlTimelineKey k) => (k.Id, k.Time, k.Object!.Alpha, k.Object.X);
        Assert.Equal(
            new[] { (0, 0, 1f, (float?)0f), (1, 25, 1f, (float?)10f), (2, 26, 0f, (float?)10f) },
            animation.Timelines[0].Keys.Select(K).ToArray()
        );
        Assert.Equal(new[] { 0, 25, 50, 75 }, animation.Timelines[1].Keys.Select(k => k.Time).ToArray());
        Assert.Equal(
            new[] { (0, 74, 0f, (float?)30f), (1, 75, 1f, (float?)30f) },
            animation.Timelines[2].Keys.Select(K).ToArray()
        );
        Assert.All(
            animation.Timelines[0].Keys.Concat(animation.Timelines[2].Keys),
            k =>
                Assert.Equal(
                    (0, 0, 0.3125f, 0.375f),
                    (k.Object!.Folder, k.Object.File, k.Object.PivotX!.Value, k.Object.PivotY!.Value)
                )
        );

        Assert.Equal(new[] { 0, 25, 50, 75 }, animation.Mainline.Select(m => m.Time).ToArray());
        Assert.Equal(new[] { 0, 1, 2, 3 }, animation.Mainline.Select(m => m.Id).ToArray());
        var refs = animation.Mainline.Select(m => m.Objects.Select(o => (o.Timeline, o.Key)).ToArray()).ToArray();
        Assert.Equal(new[] { (0, 0), (1, 0) }, refs[0]);
        Assert.Equal(new[] { (0, 1), (1, 1) }, refs[1]);
        Assert.Equal(new[] { (1, 2) }, refs[2]);
        Assert.Equal(new[] { (2, 1), (1, 3) }, refs[3]);
        Assert.Equal(new[] { 1, 0 }, animation.Mainline[3].Objects.Select(o => o.ZIndex).ToArray());
    }

    [Fact]
    public void Plan_WritesOneFrameAnimationsWithLengthTwentySix()
    {
        var kit = new ScmlExportKit();

        var animation = kit.Plan(Rep("one", AnimFacing.Down, 40, 1)).Project.Entities.Single().Animations.Single();

        Assert.Equal(26, animation.Length);
        Assert.Equal(new[] { 0 }, animation.Mainline.Select(m => m.Time).ToArray());
        Assert.Equal(new[] { 0 }, animation.Timelines.Single().Keys.Select(k => k.Time).ToArray());
    }

    [Fact]
    public void Plan_MapsMatricesToSpriterValuesAndSkipsWhatItCannotWrite()
    {
        var kit = new ScmlExportKit();
        var frame = Frame(
            Matrix("arm", "la", 0, new AnimDecomposition(30, 2, -1.5f, 0), 12.5f, -7.25f),
            El("slab", "lb", 1, 1, 2),
            El("slab", "lc", 5),
            Matrix("arm", "ld", 0, new AnimDecomposition(10, 1.5f, 0.5f, 25), 0, 0),
            El("arm", "front", 9),
            El("arm", "back", 0, a: 0, b: 0, c: 0, d: 1),
            El("head", "back", 0)
        );

        var plan = kit.Plan(
            [Variant("pose", AnimFacing.Down, 40, frame)],
            hiddenSymbols: new HashSet<uint> { KleiHash.Of("head") }
        );

        var animation = plan.Project.Entities.Single().Animations.Single();
        Assert.Equal(
            new[] { "la_0_arm", "lb_0_slab", "lc_0_slab", "ld_0_arm" },
            animation.Timelines.Select(t => t.Name).ToArray()
        );
        var o = animation.Timelines.Select(t => t.Keys.Single().Object!).ToArray();
        Assert.Equal((0, 0), (o[0].Folder, o[0].File));
        Near(12.5, o[0].X!.Value);
        Near(7.25, o[0].Y!.Value);
        Near(-30, o[0].Angle);
        Near(2, o[0].ScaleX);
        Near(-1.5, o[0].ScaleY);
        Assert.Equal(1f, o[0].Alpha);
        Assert.Equal((2, 0), (o[1].Folder, o[1].File));
        Near(1, o[1].X!.Value);
        Near(-2, o[1].Y!.Value);
        Assert.Equal((2, 5), (o[2].Folder, o[2].File));
        Near(-10, o[3].Angle);
        Near(1.5, o[3].ScaleX);
        Near(0.5, o[3].ScaleY);
        Assert.Equal(new[] { 3, 2, 1, 0 }, animation.Mainline.Single().Objects.Select(r => r.ZIndex).ToArray());
        Assert.Equal((1, 1, 1), (plan.Losses.Sheared, plan.Losses.Uncovered, plan.Losses.Degenerate));
    }

    [Fact]
    public void Plan_RefusesRatesSpriterCannotHold()
    {
        var kit = new ScmlExportKit();
        foreach (var (rate, text) in new[] { (0f, "0"), (-5f, "-5"), (float.NaN, "NaN") })
        {
            var ex = Assert.Throws<ScmlFormatException>(() => kit.Plan(Rep("idle_loop", AnimFacing.Down, rate, 2)));
            Assert.Equal($"idle_loop has frame rate {text}; Spriter projects need a positive rate.", ex.Message);
        }
    }

    [Theory]
    [InlineData(65_534u, false)]
    [InlineData(65_535u, true)]
    [InlineData(uint.MaxValue, true)]
    public void Plan_CapsTheFramesNumbersAFolderIsPaddedTo(uint number, bool refused)
    {
        var kit = new ScmlExportKit();
        var arm = kit.Build.Symbols.Single(s => s.NameHash == KleiHash.Of("arm"));
        arm.Frames.Clear();
        BuildEditKit.AddFrame(kit.Build, arm, number, 1, 0, 0, 4, 4, 1f);

        if (!refused)
        {
            Assert.Equal(
                (int)number + 1,
                kit.Plan(Rep("idle", AnimFacing.Down, 40, 1)).Project.Folders.Single(f => f.Name == "arm").Files.Count
            );
            return;
        }
        var ex = Assert.Throws<ScmlFormatException>(() => kit.Plan(Rep("idle", AnimFacing.Down, 40, 1)));
        Assert.Equal(
            FormattableString.Invariant($"Symbol arm has frame number {number:N0}; a Spriter folder holds at most 65,535 files."),
            ex.Message
        );
    }

    [Fact]
    public void Plan_RecordHoldsWhatRestoreNeedsAndMatchesTheProject()
    {
        var kit = new ScmlExportKit();
        var first = Frame(El("arm", "mystery", 0), El("head", "back", 0));
        first.Events.Add(KleiHash.Of("e1"));
        var v = Variant("idle", AnimFacing.Down, 30, first, Frame(El("arm", "mystery", 1)));
        var empty = Variant("nothing", AnimFacing.Down, 30);
        var variants = new[] { v, empty };

        var plan = kit.Plan(variants);

        var record = plan.Record;
        Assert.Equal("fx", record.BuildName);
        Assert.Equal(Hex(AnimBinary.Write(kit.Source(variants))), record.AnimBinHash);
        Assert.Equal(Hex(BuildBinary.Write(kit.Build)), record.BuildBinHash);
        var entry = Assert.Single(Assert.Single(record.Entities).Animations);
        Assert.Equal(
            ("idle", (byte)AnimFacing.Down, KleiHash.Of("ent"), 30f),
            (entry.Name, entry.Facing, entry.BankHash, entry.FrameRate)
        );
        Assert.Equal(0, entry.Id);
        Assert.Equal(new[] { KleiHash.Of("e1") }, entry.Frames[0].Events.ToArray());
        Assert.Equal((0f, 0f, 10f, 10f), (entry.Frames[0].X, entry.Frames[0].Y, entry.Frames[0].Width, entry.Frames[0].Height));
        Assert.Equal(
            new[]
            {
                (KleiHash.Of("mystery"), (string?)null, KleiHash.Of("arm"), (string?)"arm"),
                (KleiHash.Of("back"), "back", KleiHash.Of("head"), "head"),
            },
            entry.Timelines.Select(t => (t.LayerHash, t.LayerName, t.SymbolHash, t.SymbolName)).ToArray()
        );
        var slab = record.Symbols.Single(s => s.Hash == KleiHash.Of("slab"));
        Assert.Equal(new[] { (0u, 3u), (5u, 1u) }, slab.Frames.Select(f => (f.Number, f.Duration)).ToArray());
        Assert.Equal(new ScmlRecordMatch(1, 1), record.Match(plan.Project));
        var animation = plan.Project.Entities.Single().Animations.Single();
        Assert.Equal(ScmlRecord.Fingerprint(plan.Project, plan.Project.Entities.Single(), animation), entry.Fingerprint);
        Assert.Single(plan.Project.Entities.Single().Animations);
    }

    // Hand counts: see the comments beside each variant.
    private static (ScmlExportKit Kit, Animation[] Variants) LossFixture()
    {
        var kit = new ScmlExportKit();
        var f0 = Frame(Matrix("arm", "limb1", 0, new AnimDecomposition(10, 1, 1, 25), 0, 0), El("slab", "front", 5));
        f0.Events.AddRange([KleiHash.Of("e1"), KleiHash.Of("e2")]);
        var variants = new[]
        {
            // 30 fps, Down: one sheared element, one frame number 5 of a symbol with frames {0, 5} (padded to 0 … 5, so no bounds loss), one degenerate element,
            // one uncovered frame number (arm 7), a hash-only layer "mystery", a zero-width frame (flat), layer "limb1".
            Variant(
                "idle",
                AnimFacing.Down,
                30,
                f0,
                Frame(El("arm", "limb1", 1), El("slab", "front", 1), El("arm", "front", 0, a: 0, b: 0, c: 0, d: 1)),
                Frame(El("arm", "limb1", 7), El("flat", "mystery", 0))
            ),
            Variant("idle", AnimFacing.Down, 40, Frame(El("arm", "front", 0))), // a duplicate name and facing, one event below
            Variant("walk", AnimFacing.Up | AnimFacing.Left, 30, Frame(El("arm", "front", 0))), // no suffix: _f6
            Variant("turn", AnimFacing.UpLeft | AnimFacing.UpRight, 40, Frame(El("arm", "front", 0))), // _upside reads back correctly
        };
        variants[1].Frames[0].Events.Add(KleiHash.Of("e3"));
        return (kit, variants);
    }

    [Fact]
    public void Plan_LossCountsMatchTheHandCountedFixture()
    {
        var (kit, variants) = LossFixture();

        var plan = kit.Plan(variants);

        Assert.Equal(
            new ScmlLosses(
                Sheared: 1,
                Uncovered: 1,
                Degenerate: 1,
                ZeroSizeFrames: 1,
                DuplicateNames: 1,
                LayerNamesWithDigits: 1,
                HashOnlyNames: 1,
                UnmappedFacings: 1,
                Durations: 1,
                Events: 3,
                NonKleiRate: 30f,
                BoundsElements: 0,
                RateAnimations: 2,
                Animations: 4
            ),
            plan.Losses
        );
        Assert.Equal(
            new[]
            {
                "1 sheared element loses its shear.",
                "1 element showing a frame the build does not have is left out.",
                "1 element with no size is left out.",
                "1 frame has no width or height.",
                "1 animation shares a name and facing and gets _2, _3 … .",
            },
            plan.Losses.NeverRestored().ToArray()
        );
        Assert.Equal(
            "Klei's autocompiler drops 3 events, 1 frame duration, 1 layer name, 1 hash-only name, 1 facing and the 30 fps rate when it next rebuilds; Compile to anim zip with Restore keeps them.",
            plan.Losses.RestoreOnlyClause()
        );
        Assert.Equal(
            new[]
            {
                "1 elements carry shear, which Spriter cannot hold; they export without it.",
                "1 elements show a frame the build does not have; they are left out.",
                "1 elements have no size; they are left out.",
                "1 frames have no width or height.",
                "1 animations share a name and facing; they get _2, _3 … .",
                "1 layer names contain 0 or 1, which Klei's compiler shortens.",
                "1 names exist only as hashes.",
                "1 animations face directions Klei's compiler cannot name.",
                "1 frame durations differ from what Klei's compiler writes.",
                "3 events are not part of SCML.",
                "2 of 4 animations run at 30 fps; Klei's compiler writes 40 fps.",
                "Compile to anim zip with Restore keeps them.",
            },
            plan.Losses.Lines().ToArray()
        );
    }

    [Fact]
    public void Plan_CountsAKleiBuildAnimationsDurationRule()
    {
        var kit = new ScmlExportKit();
        var frames = new[] { Frame(El("arm", "front", 0)) };

        // With a first animation named BUILD every symbol frame would be written with duration 10, so all 7 frames of the
        // main build differ; with BUILD_PLAYER or no such animation Klei writes 1, so only slab #0 (duration 3) differs.
        // Klei compares the written name exactly (main.cpp 2478), so BUILD_PLAYER faces all eight directions to stay unsuffixed;
        // BUILD written as BUILD_down still starts with BUILD and gets 10.
        var withBuild = kit.Plan([Variant("BUILD", AnimFacing.Down, 40, frames), Variant("idle", AnimFacing.Down, 40, frames)]);
        var player = kit.Plan([Variant("BUILD_PLAYER", (AnimFacing)255, 40, frames)]);
        var without = kit.Plan([Variant("idle", AnimFacing.Down, 40, frames)]);

        Assert.Equal(7, kit.Build.Symbols.Sum(s => s.Frames.Count));
        Assert.Equal(7, withBuild.Losses.Durations);
        Assert.Equal(1, player.Losses.Durations);
        Assert.Equal(1, without.Losses.Durations);
    }
}
