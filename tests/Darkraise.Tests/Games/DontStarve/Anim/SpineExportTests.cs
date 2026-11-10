namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.IO.Compression;
using System.Text.Json;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;

public sealed class SpineExportTests(ITestOutputHelper output)
{
    private sealed class PageAdapter(IReadOnlyList<BuildPagePixels> pages) : IAtlasPages
    {
        public KtexLevel? Page(int index) =>
            index >= 0 && index < pages.Count
                ? new KtexLevel(pages[index].Width, pages[index].Height, pages[index].Premultiplied)
                : null;
    }

    private sealed class MapSource(Dictionary<uint, ResolvedSymbol> map) : IAnimSymbolSource
    {
        public ResolvedSymbol? Resolve(uint symbolHash) => map.TryGetValue(symbolHash, out var r) ? r : null;
    }

    // Build "fx" (128 x 64 page): arm frames 0 and 1, head, a half-transparent ghost, and tiny symbols whose names
    // collide once turned into track names or image paths. Build "retina" holds "big" at texture scale 2.
    private sealed class Fixture
    {
        private readonly BuildFile build = new() { Name = "fx" };
        private readonly BuildFile retina = new() { Name = "retina" };
        private readonly List<BuildPagePixels> pages = [BuildEditKit.BlankPage(128, 64)];
        private readonly List<BuildPagePixels> retinaPages = [BuildEditKit.BlankPage(64, 64)];
        private readonly Dictionary<uint, string> known = [];

        public Fixture()
        {
            var arm = BuildEditKit.NewSymbol(build, "arm");
            BuildEditKit.PutFrame(build, pages, arm, 0, 0, 0, 0, 16, 16, 1, x: 3, y: -2);
            BuildEditKit.PutFrame(build, pages, arm, 1, 0, 16, 0, 16, 16, 2);
            var head = BuildEditKit.NewSymbol(build, "head");
            BuildEditKit.PutFrame(build, pages, head, 0, 0, 0, 32, 32, 16, 3);
            var ghost = BuildEditKit.NewSymbol(build, "ghost");
            BuildEditKit.Fill(pages[0], 64, 0, 8, 8, 50, 0, 0, 100);
            BuildEditKit.AddFrame(build, ghost, 0, 1, 0, 0, 8, 8, 1f, new KitQuad(0, 128, 64, 64, 0, 8, 8));
            int slot = 0;
            foreach (string tiny in new[] { "unused", "a_b", "a", "x/y", "x_y" })
                BuildEditKit.PutFrame(build, pages, BuildEditKit.NewSymbol(build, tiny), 0, 0, 8 * slot, 48, 8, 8, 10 + slot++);
            var big = BuildEditKit.NewSymbol(retina, "big");
            BuildEditKit.PutFrame(retina, retinaPages, big, 0, 0, 0, 0, 16, 16, 5, scale: 2f);
            foreach (
                string name in new[]
                {
                    "arm",
                    "head",
                    "ghost",
                    "unused",
                    "a_b",
                    "a",
                    "x/y",
                    "x_y",
                    "big",
                    "limb",
                    "top",
                    "fx",
                    "c",
                    "b_c",
                }
            )
                known[KleiHash.Of(name)] = name;
        }

        public string NameOf(uint hash) => known.GetValueOrDefault(hash) ?? $"0x{hash:X8}";

        public AnimExportScene Scene(IReadOnlySet<uint>? hiddenSymbols = null, IReadOnlySet<uint>? hiddenLayers = null)
        {
            var map = new Dictionary<uint, ResolvedSymbol>();
            foreach (var s in build.Symbols)
                map[s.NameHash] = new ResolvedSymbol(build, s, new PageAdapter(pages), "fx");
            foreach (var s in retina.Symbols)
                map[s.NameHash] = new ResolvedSymbol(retina, s, new PageAdapter(retinaPages), "retina");
            return new AnimExportScene(
                new MapSource(map),
                hiddenSymbols ?? new HashSet<uint>(),
                hiddenLayers ?? new HashSet<uint>(),
                null,
                h => known.GetValueOrDefault(h)
            );
        }

        public static Animation Anim(string name, AnimFacing facing, params AnimFrame[] frames)
        {
            var v = new Animation
            {
                Name = name,
                Facing = facing,
                FrameRate = 30,
            };
            v.Frames.AddRange(frames);
            return v;
        }

        // Frame 1 swaps the draw order and shows arm frame 1 with a negative determinant, frame 2 drops the head
        // and brings in the ghost, frame 3 is empty. The arm and the head overlap in frames 0 and 1.
        public static Animation Mix(AnimFacing facing = AnimFacing.Up) =>
            Anim(
                "mix",
                facing,
                AnimEditingKit.Frame(
                    0,
                    AnimEditingKit.El("arm", 6.3f, -8.7f, "limb", 0, 0.9f, 0.2f, -0.35f, 1.1f),
                    AnimEditingKit.El("head", -4.4f, -4.6f, "top", 0, -1f, 0f, 0f, 1f)
                ),
                AnimEditingKit.Frame(
                    0,
                    AnimEditingKit.El("head", -4.4f, -4.6f, "top", 0, 0.95f, 0.1f, 0.05f, 1f),
                    AnimEditingKit.El("arm", 7.7f, -9.1f, "limb", 1, 0.8f, -0.3f, 0.3f, -0.9f)
                ),
                AnimEditingKit.Frame(
                    0,
                    AnimEditingKit.El("arm", 7.7f, -9.1f, "limb", 1, 0.8f, -0.3f, 0.3f, -0.9f),
                    AnimEditingKit.El("ghost", -3.3f, 1.7f, "fx", 0, 0.9f, 0.1f, -0.2f, 1f)
                ),
                AnimEditingKit.Frame(0)
            );
    }

    private static string? ExpectedAttachment(IAnimSymbolSource symbols, Func<uint, string> nameOf, AnimElement el)
    {
        if (symbols.Resolve(el.SymbolHash) is not { } resolved)
            return null;
        var covering = resolved.Symbol.Frames.FirstOrDefault(f =>
            f.FrameNumber <= el.SymbolFrame && el.SymbolFrame <= f.FrameNumber + Math.Max(f.Duration, 1u) - 1
        );
        return covering is null ? null : $"{nameOf(el.SymbolHash)}-{covering.FrameNumber}";
    }

    private static void Near(double expected, double actual, double tolerance, string where) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"{where}: expected {expected}, got {actual}");

    private static MemoryRasterSink Decode(MemoryExportSink sink, string path)
    {
        var raster = new MemoryRasterSink();
        Darkraise.Imaging.Formats.Png.PngDecoder.Decode(sink.Files[$"images/{path}.png"], raster, CancellationToken.None);
        return raster;
    }

    private static byte[] Write(
        AnimExportScene scene,
        IReadOnlyList<Animation> variants,
        MemoryExportSink sink,
        out SpineExportResult result
    )
    {
        result = SpineExport.Write(scene, variants, "out.json", sink, CancellationToken.None);
        return sink.Files["out.json"];
    }

    // Every track of every frame: the bone's world matrix is the element's matrix with Y flipped, the attachment is
    // the expected one (none for a miss, a degenerate element or an absent track), the draw order is the elements'.
    private static void AssertMatchesElements(
        SpineTestRuntime rt,
        string animation,
        Animation v,
        Func<uint, string> nameOf,
        Func<AnimElement, string?> attachmentOf
    )
    {
        for (int f = 0; f < v.Frames.Count; f++)
        {
            var state = rt.Evaluate(animation, f / (double)v.FrameRate);
            var seen = new Dictionary<(uint, uint), int>();
            var frontToBack = new List<string>();
            foreach (var el in v.Frames[f].Elements)
            {
                var key = (el.SymbolHash, el.LayerHash);
                int k = seen.GetValueOrDefault(key);
                seen[key] = k + 1;
                string bone = $"{nameOf(el.SymbolHash)}_{nameOf(el.LayerHash)}_{k}";
                string where = $"{animation} frame {f} {bone}";
                frontToBack.Add(bone);
                var w = state.Bones[bone];
                if (Math.Sqrt((double)el.A * el.A + (double)el.B * el.B) < AnimMatrix.DegenerateScale)
                {
                    Assert.Null(state.Attachments[bone]);
                    Near(0, Math.Abs(w.Xx) + Math.Abs(w.Xy) + Math.Abs(w.Yx) + Math.Abs(w.Yy), 1e-9, where);
                }
                else
                {
                    Near(el.A, w.Xx, 1e-4, where);
                    Near(-el.B, w.Xy, 1e-4, where);
                    Near(-el.C, w.Yx, 1e-4, where);
                    Near(el.D, w.Yy, 1e-4, where);
                    Assert.Equal(attachmentOf(el), state.Attachments[bone]);
                }
                Near(el.Tx, w.Tx, 1e-3, where);
                Near(-el.Ty, w.Ty, 1e-3, where);
            }
            foreach (string slot in rt.SlotNames.Except(frontToBack))
                Assert.Null(state.Attachments[slot]);
            Assert.Equal(Enumerable.Reverse(frontToBack), state.DrawOrder.Where(frontToBack.Contains));
        }
    }

    [Theory]
    [InlineData(2, "_up")]
    [InlineData(8, "_down")]
    [InlineData(4, "_left")]
    [InlineData(1, "_right")]
    [InlineData(5, "_side")]
    [InlineData(48, "_upside")]
    [InlineData(192, "_downside")]
    [InlineData(32, "_upleft")]
    [InlineData(16, "_upright")]
    [InlineData(128, "_downleft")]
    [InlineData(64, "_downright")]
    [InlineData(240, "_45s")]
    [InlineData(15, "_90s")]
    [InlineData(0, null)]
    [InlineData(255, null)]
    [InlineData(3, null)]
    [InlineData(10, null)]
    public void AnimFacingNames_MapsEachListedSuffixToItsFacingMask(int mask, string? suffix)
    {
        Assert.Equal(suffix, AnimFacingNames.Suffix((AnimFacing)mask));
    }

    [Theory]
    [InlineData("idle:8", "idle")]
    [InlineData("walk:2 run:2", "walk run")]
    [InlineData("run:2 run:8 run:5", "run_up run_down run_side")]
    [InlineData("run:3 run:255", "run_f3 run_f255")]
    [InlineData("idle:8 idle:8 idle:8", "idle idle_2 idle_3")]
    [InlineData("run:2 run:2 run:8", "run_up run_up_2 run_down")]
    [InlineData("run:2 run:8 run_up:8", "run_up run_down run_up_2")]
    public void AnimationNames_AddTheFacingSuffixOnlyWhereTheBankHoldsSeveralFacings_AndDedupe(string variants, string expected)
    {
        var list = variants
            .Split(' ')
            .Select(token => token.Split(':'))
            .Select(p => Fixture.Anim(p[0], (AnimFacing)byte.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)))
            .ToList();

        Assert.Equal(expected.Split(' '), SpineExport.AnimationNames(list));
    }

    private static SpineWorld Recompose(SpineBonePose p)
    {
        const double d2r = Math.PI / 180;
        return new SpineWorld(
            Math.Cos((p.Rotation + p.ShearX) * d2r) * p.ScaleX,
            Math.Sin((p.Rotation + p.ShearX) * d2r) * p.ScaleX,
            Math.Cos((p.Rotation + 90 + p.ShearY) * d2r) * p.ScaleY,
            Math.Sin((p.Rotation + 90 + p.ShearY) * d2r) * p.ScaleY,
            p.X,
            p.Y
        );
    }

    private static double AngleGap(double expected, double actual) => Math.Abs(Math.IEEERemainder(actual - expected, 360));

    [Theory]
    [InlineData(1f, 0f, 0f, 1f, 0.0, 1.0, 1.0, 0.0)]
    [InlineData(0f, 1f, -1f, 0f, -90.0, 1.0, 1.0, 0.0)]
    [InlineData(-1f, 0f, 0f, 1f, 180.0, 1.0, -1.0, 0.0)]
    [InlineData(1f, 0f, 0f, -1f, 0.0, 1.0, -1.0, 0.0)]
    [InlineData(1f, 0f, 0.5f, 1f, 0.0, 1.0, 1.118034, 26.565051)]
    public void SpineBoneMath_Decompose_GivesSpinesRotationScaleAndShear(
        float a,
        float b,
        float c,
        float d,
        double rotation,
        double scaleX,
        double scaleY,
        double shearY
    )
    {
        var pose = SpineBoneMath.Decompose(new AnimElement(1, 0, 1, a, b, c, d, 5f, 7f, 0));

        Assert.NotNull(pose);
        Assert.Equal(0.0, AngleGap(rotation, pose.Value.Rotation), 1e-4);
        Assert.Equal(scaleX, pose.Value.ScaleX, 1e-5);
        Assert.Equal(scaleY, pose.Value.ScaleY, 1e-5);
        Assert.Equal(0.0, AngleGap(shearY, pose.Value.ShearY), 1e-4);
        Assert.Equal(0.0, pose.Value.ShearX);
        Assert.Equal((5.0, -7.0), (pose.Value.X, pose.Value.Y));
    }

    [Theory]
    [InlineData(0.9f, 0.2f, -0.35f, 1.1f)]
    [InlineData(0.8f, -0.3f, 0.3f, -0.9f)]
    [InlineData(-2f, 0.5f, 1.5f, 3f)]
    [InlineData(0f, 2f, -2f, 0f)]
    [InlineData(12.5f, -4f, 7f, -30f)]
    [InlineData(3e-6f, 0f, 0f, 3e-6f)]
    [InlineData(1f, 0f, 3f, 0.001f)]
    public void SpineBoneMath_Decompose_RecomposesToTheYFlippedMatrix(float a, float b, float c, float d)
    {
        var pose = SpineBoneMath.Decompose(new AnimElement(1, 0, 1, a, b, c, d, 3f, -4f, 0))!.Value;

        var w = Recompose(pose);

        double tolerance = 1e-5 * Math.Max(Math.Max(Math.Abs(a), Math.Abs(b)), Math.Max(Math.Abs(c), Math.Abs(d)));
        Near(a, w.Xx, tolerance, "a");
        Near(-b, w.Xy, tolerance, "b");
        Near(-c, w.Yx, tolerance, "c");
        Near(d, w.Yy, tolerance, "d");
        Assert.Equal((3.0, 4.0), (w.Tx, w.Ty));
    }

    [Theory]
    [InlineData(0f, 0f, 1f, 1f)]
    [InlineData(5e-7f, 0f, 3f, 2f)]
    [InlineData(0f, 4e-7f, 3f, 2f)]
    public void SpineBoneMath_Decompose_IsNullWhenTheFirstColumnIsShorterThanTheDegenerateScale(
        float a,
        float b,
        float c,
        float d
    )
    {
        Assert.Null(SpineBoneMath.Decompose(new AnimElement(1, 0, 1, a, b, c, d, 0, 0, 0)));
        Assert.NotNull(SpineBoneMath.Decompose(new AnimElement(1, 0, 1, 2e-6f, 0f, c, d, 0, 0, 0)));
    }

    [Fact]
    public void Write_EvaluatesToEachElementsMatrix_WithYFlipped_AttachmentsAndDrawOrder()
    {
        var fx = new Fixture();
        var v = Fixture.Mix();
        var scene = fx.Scene();
        var sink = new MemoryExportSink();

        var bytes = Write(scene, [v], sink, out var result);

        using var json = JsonDocument.Parse(bytes);
        var rt = new SpineTestRuntime(json, sink.Files);
        AssertMatchesElements(rt, "mix", v, fx.NameOf, el => ExpectedAttachment(scene.Symbols, fx.NameOf, el));
        Assert.Equal((0, 3), (result.Misses, result.Bones));
    }

    [Fact]
    public void Write_TracksFollowTheEditorsOccurrenceMatching()
    {
        var fx = new Fixture();
        var v = Fixture.Anim(
            "occ",
            AnimFacing.Down,
            AnimEditingKit.Frame(
                0,
                AnimEditingKit.El("arm", 0, 0, "limb"),
                AnimEditingKit.El("arm", 5, 0, "limb"),
                AnimEditingKit.El("head", 9, 0, "top")
            ),
            AnimEditingKit.Frame(
                0,
                AnimEditingKit.El("head", 9, 1, "top"),
                AnimEditingKit.El("arm", 6, 2, "limb"),
                AnimEditingKit.El("arm", 1, 3, "limb")
            )
        );
        var sink = new MemoryExportSink();
        var bytes = Write(fx.Scene(), [v], sink, out _);
        using var json = JsonDocument.Parse(bytes);
        var rt = new SpineTestRuntime(json, sink.Files);
        string[] boneOfFrame0Element = ["arm_limb_0", "arm_limb_1", "head_top_0"];

        var state = rt.Evaluate("occ", 1 / 30.0);

        var matches = AnimEditing.MatchAcross(v, 0, [0, 1, 2], [1]);
        Assert.Equal(3, matches.Count);
        for (int e = 0; e < 3; e++)
        {
            var partner = v.Frames[1].Elements[matches[e].Element];
            Near(partner.Tx, state.Bones[boneOfFrame0Element[e]].Tx, 1e-3, boneOfFrame0Element[e]);
            Near(-partner.Ty, state.Bones[boneOfFrame0Element[e]].Ty, 1e-3, boneOfFrame0Element[e]);
        }
    }

    [Fact]
    public void Write_OnePngPerUsedSymbolFrame_AllUnderTheDefaultSkin_WithUniqueNames()
    {
        var fx = new Fixture();
        var sink = new MemoryExportSink();

        var bytes = Write(fx.Scene(), [Fixture.Mix()], sink, out var result);

        Assert.Equal(sink.Created.Count, sink.Created.Distinct().Count());
        using var json = JsonDocument.Parse(bytes);
        var skins = json.RootElement.GetProperty("skins");
        Assert.Equal(1, skins.GetArrayLength());
        Assert.Equal("default", skins[0].GetProperty("name").GetString());
        var paths = new List<string>();
        foreach (var slot in skins[0].GetProperty("attachments").EnumerateObject())
        foreach (var attachment in slot.Value.EnumerateObject())
            paths.Add(attachment.Value.GetProperty("path").GetString()!);
        Assert.Equal(new[] { "arm/arm-0", "arm/arm-1", "ghost/ghost-0", "head/head-0" }, paths.Order(StringComparer.Ordinal));
        foreach (string p in paths)
            Assert.True(sink.Files.ContainsKey($"images/{p}.png"), p);
        var pngs = sink.Files.Keys.Where(k => k.StartsWith("images/", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, pngs.Count);
        Assert.Equal(4, result.Images);
        Assert.DoesNotContain("images/unused/unused-0.png", pngs);

        var arm = Decode(sink, "arm/arm-0");
        Assert.Equal(new SizeI(16, 16), arm.Size);
        var pattern = BuildEditKit.Pattern(16, 16, 1);
        var expectedBgra = new byte[pattern.Length];
        for (int i = 0; i < pattern.Length; i += 4)
            (expectedBgra[i], expectedBgra[i + 1], expectedBgra[i + 2], expectedBgra[i + 3]) = (
                pattern[i + 2],
                pattern[i + 1],
                pattern[i],
                pattern[i + 3]
            );
        Assert.Equal(expectedBgra, arm.Pixels);
        Assert.Equal(new SizeI(32, 16), Decode(sink, "head/head-0").Size);
        var ghost = Decode(sink, "ghost/ghost-0");
        Assert.Equal(new SizeI(8, 8), ghost.Size);
        Assert.Equal((0, 0, 100), (ghost.Pixels[0], ghost.Pixels[1], ghost.Pixels[3]));
        Assert.InRange((int)ghost.Pixels[2], 127, 128);

        var armPlacement = skins[0].GetProperty("attachments").GetProperty("arm_limb_0").GetProperty("arm-0");
        Assert.Equal(
            (3.0, 2.0, 16.0, 16.0),
            (
                armPlacement.GetProperty("x").GetDouble(),
                armPlacement.GetProperty("y").GetDouble(),
                armPlacement.GetProperty("width").GetDouble(),
                armPlacement.GetProperty("height").GetDouble()
            )
        );

        var bones = json
            .RootElement.GetProperty("bones")
            .EnumerateArray()
            .Select(b => b.GetProperty("name").GetString()!)
            .ToList();
        var slots = json
            .RootElement.GetProperty("slots")
            .EnumerateArray()
            .Select(s => s.GetProperty("name").GetString()!)
            .ToList();
        Assert.Equal(bones.Count, bones.Distinct().Count());
        Assert.Equal(slots.Count, slots.Distinct().Count());
        Assert.Equal((result.Bones + 1, result.Bones), (bones.Count, slots.Count));
        var animations = json.RootElement.GetProperty("animations").EnumerateObject().Select(a => a.Name).ToList();
        Assert.Equal(new[] { "mix" }, animations);
    }

    [Fact]
    public void Write_SetupPoseIsIdentity_NoAttachmentIsShown_AndSlotsRunBackToFrontFromTheFirstFrame()
    {
        var fx = new Fixture();
        var v = Fixture.Mix();
        var scene = fx.Scene();
        var sink = new MemoryExportSink();

        var bytes = Write(scene, [v], sink, out _);

        using var json = JsonDocument.Parse(bytes);
        var root = json.RootElement;
        var skeleton = root.GetProperty("skeleton");
        Assert.Equal(
            ("4.2.00", "./images/"),
            (skeleton.GetProperty("spine").GetString(), skeleton.GetProperty("images").GetString())
        );
        var measured = AnimExportBounds.Measure(scene, [v], CancellationToken.None);
        float l = float.MaxValue,
            t = float.MaxValue,
            r = float.MinValue,
            b = float.MinValue;
        for (int f = 0; f < v.Frames.Count; f++)
        {
            var fb = measured.Frame(v, f);
            if (fb.IsEmpty)
                continue;
            (l, t, r, b) = (Math.Min(l, fb.Left), Math.Min(t, fb.Top), Math.Max(r, fb.Right), Math.Max(b, fb.Bottom));
        }
        Assert.Equal((int)MathF.Ceiling(r) - (int)MathF.Floor(l), skeleton.GetProperty("width").GetInt32());
        Assert.Equal((int)MathF.Ceiling(b) - (int)MathF.Floor(t), skeleton.GetProperty("height").GetInt32());
        var bones = root.GetProperty("bones").EnumerateArray().ToList();
        Assert.Equal(new[] { "name" }, bones[0].EnumerateObject().Select(p => p.Name));
        Assert.All(bones.Skip(1), bone => Assert.Equal(new[] { "name", "parent" }, bone.EnumerateObject().Select(p => p.Name)));
        Assert.All(bones.Skip(1), bone => Assert.Equal("root", bone.GetProperty("parent").GetString()));
        var slots = root.GetProperty("slots").EnumerateArray().ToList();
        Assert.Equal(new[] { "head_top_0", "arm_limb_0", "ghost_fx_0" }, slots.Select(s => s.GetProperty("name").GetString()));
        Assert.All(slots, slot => Assert.Equal(new[] { "name", "bone" }, slot.EnumerateObject().Select(p => p.Name)));
        Assert.All(slots, slot => Assert.Equal(slot.GetProperty("name").GetString(), slot.GetProperty("bone").GetString()));
    }

    [Fact]
    public void Write_AnImageOfA2xBuild_KeepsFullResolution_WhileTheAttachmentKeepsTheFrameSize()
    {
        var fx = new Fixture();
        var v = Fixture.Anim("big", AnimFacing.Down, AnimEditingKit.Frame(0, AnimEditingKit.El("big")));
        var sink = new MemoryExportSink();

        var bytes = Write(fx.Scene(), [v], sink, out _);

        using var json = JsonDocument.Parse(bytes);
        Assert.Equal(new SizeI(16, 16), Decode(sink, "big/big-0").Size);
        var placement = json
            .RootElement.GetProperty("skins")[0]
            .GetProperty("attachments")
            .GetProperty("big_big_0")
            .GetProperty("big-0");
        Assert.Equal((8.0, 8.0), (placement.GetProperty("width").GetDouble(), placement.GetProperty("height").GetDouble()));
    }

    [Fact]
    public void Write_ADegenerateElement_KeysScaleZeroKeepsItsPosition_AndShowsNoAttachment()
    {
        var fx = new Fixture();
        var v = Fixture.Anim(
            "flat",
            AnimFacing.Down,
            AnimEditingKit.Frame(0, AnimEditingKit.El("arm", 4, 6, "limb", 0, 0, 0, 0, 1))
        );
        var sink = new MemoryExportSink();

        var bytes = Write(fx.Scene(), [v], sink, out var result);

        using var json = JsonDocument.Parse(bytes);
        var rt = new SpineTestRuntime(json, sink.Files);
        var state = rt.Evaluate("flat", 0);
        Assert.Null(state.Attachments["arm_limb_0"]);
        var w = state.Bones["arm_limb_0"];
        Assert.Equal((4.0, -6.0), (Math.Round(w.Tx, 6), Math.Round(w.Ty, 6)));
        Assert.Equal(0.0, Math.Abs(w.Xx) + Math.Abs(w.Xy) + Math.Abs(w.Yx) + Math.Abs(w.Yy), 9);
        Assert.Equal(0, result.Misses);
    }

    [Fact]
    public void Write_CountsMisses_NumbersOccurrences_AndNamesAnUnnamedHashInHex()
    {
        var fx = new Fixture();
        var v = Fixture.Anim(
            "miss",
            AnimFacing.Down,
            AnimEditingKit.Frame(
                0,
                AnimEditingKit.El("nope"),
                AnimEditingKit.El("arm", 0, 0, null, 9),
                AnimEditingKit.El("arm", 3, 3, null, 0)
            )
        );
        var sink = new MemoryExportSink();

        var bytes = Write(fx.Scene(), [v], sink, out var result);

        using var json = JsonDocument.Parse(bytes);
        var rt = new SpineTestRuntime(json, sink.Files);
        string nope = $"0x{KleiHash.Of("nope"):X8}";
        var state = rt.Evaluate("miss", 0);
        Assert.Equal((2, 3), (result.Misses, result.Bones));
        Assert.Null(state.Attachments[$"{nope}_{nope}_0"]);
        Assert.Null(state.Attachments["arm_arm_0"]);
        Assert.Equal("arm-0", state.Attachments["arm_arm_1"]);
    }

    private sealed class CountingPages(KtexLevel page) : IAtlasPages
    {
        public int Calls;

        public KtexLevel? Page(int index)
        {
            Calls++;
            return index == 0 ? page : null;
        }
    }

    [Theory]
    [InlineData(1e9f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(-1f)]
    [InlineData(1f)]
    public void Write_APageIndexOutsideTheBuildsAtlasNames_IsAMiss_AndNeverSizesThePageList(float w)
    {
        var (bad, badSymbol) = AnimCompositorTests.Quad("bad", 4, 4);
        bad.AtlasNames.Add("atlas-0.tex");
        for (int i = 0; i < bad.Vertices.Count; i++)
            bad.Vertices[i] = bad.Vertices[i] with { W = w };
        var (good, goodSymbol) = AnimCompositorTests.Quad("good", 4, 4);
        good.AtlasNames.Add("atlas-0.tex");
        var badPages = new CountingPages(AnimCompositorTests.Solid(255, 0, 0));
        var map = new Dictionary<uint, ResolvedSymbol>
        {
            [badSymbol.NameHash] = new ResolvedSymbol(bad, badSymbol, badPages, "bad"),
            [goodSymbol.NameHash] = new ResolvedSymbol(
                good,
                goodSymbol,
                new CountingPages(AnimCompositorTests.Solid(0, 255, 0)),
                "good"
            ),
        };
        var scene = new AnimExportScene(new MapSource(map), new HashSet<uint>(), new HashSet<uint>(), null, _ => null);
        var v = Fixture.Anim(
            "pages",
            AnimFacing.Up,
            AnimEditingKit.Frame(
                0,
                AnimEditingKit.El("bad", 0, 0, "fx", 0, 1, 0, 0, 1),
                AnimEditingKit.El("good", 6, 0, "fx", 0, 1, 0, 0, 1)
            )
        );
        var sink = new MemoryExportSink();

        var result = SpineExport.Write(scene, [v], "out.json", sink, CancellationToken.None);

        Assert.Equal((1, 1), (result.Misses, result.Images));
        Assert.True(badPages.Calls <= 1, $"the bad build's pages were asked for {badPages.Calls} times");
    }

    [Fact]
    public void Write_ReportsTheLargestPerFrameMissCount_NotTheRunTotal()
    {
        // Task 10 prints Misses as the worst frame's count of undrawn elements (Contracts §Copy); the run total here is 5.
        var fx = new Fixture();
        var worst = Fixture.Anim(
            "worst",
            AnimFacing.Down,
            AnimEditingKit.Frame(0, AnimEditingKit.El("nope")),
            AnimEditingKit.Frame(0, AnimEditingKit.El("nope"), AnimEditingKit.El("nope")),
            AnimEditingKit.Frame(0, AnimEditingKit.El("nope"))
        );
        var other = Fixture.Anim("other", AnimFacing.Down, AnimEditingKit.Frame(0, AnimEditingKit.El("nope")));
        var sink = new MemoryExportSink();

        _ = Write(fx.Scene(), [worst, other], sink, out var result);

        Assert.Equal(2, result.Misses);
    }

    [Fact]
    public void Write_CollidingTrackNamesAndImagePaths_GetNumericSuffixes()
    {
        var fx = new Fixture();
        var v = Fixture.Anim(
            "collide",
            AnimFacing.Down,
            AnimEditingKit.Frame(
                0,
                AnimEditingKit.El("a_b", 0, 0, "c"),
                AnimEditingKit.El("a", 5, 0, "b_c"),
                AnimEditingKit.El("x/y", 10, 0),
                AnimEditingKit.El("x_y", 15, 0)
            )
        );
        var sink = new MemoryExportSink();

        var bytes = Write(fx.Scene(), [v], sink, out _);

        using var json = JsonDocument.Parse(bytes);
        var bones = json
            .RootElement.GetProperty("bones")
            .EnumerateArray()
            .Select(b => b.GetProperty("name").GetString())
            .ToList();
        Assert.Equal(new[] { "root", "a_b_c_0", "a_b_c_0_2", "x/y_x/y_0", "x_y_x_y_0" }, bones);
        var attachments = json.RootElement.GetProperty("skins")[0].GetProperty("attachments");
        Assert.Equal("x_y/x_y-0", attachments.GetProperty("x/y_x/y_0").GetProperty("x/y-0").GetProperty("path").GetString());
        Assert.Equal("x_y/x_y-0_2", attachments.GetProperty("x_y_x_y_0").GetProperty("x_y-0").GetProperty("path").GetString());
        Assert.True(sink.Files.ContainsKey("images/x_y/x_y-0.png") && sink.Files.ContainsKey("images/x_y/x_y-0_2.png"));
    }

    [Fact]
    public void Write_LeavesOutHiddenSymbolsAndLayers()
    {
        var fx = new Fixture();
        var scene = fx.Scene(new HashSet<uint> { KleiHash.Of("ghost") }, new HashSet<uint> { KleiHash.Of("limb") });
        var sink = new MemoryExportSink();

        var bytes = Write(scene, [Fixture.Mix()], sink, out _);

        using var json = JsonDocument.Parse(bytes);
        Assert.Equal(
            new[] { "root", "head_top_0" },
            json.RootElement.GetProperty("bones").EnumerateArray().Select(b => b.GetProperty("name").GetString())
        );
    }

    [Fact]
    public void Write_EveryAnimationInTheBank_SharesBonesAndSlots_AndNamesAnimationsByFacing()
    {
        var fx = new Fixture();
        var up = Fixture.Mix(AnimFacing.Up);
        var down = Fixture.Anim("mix", AnimFacing.Down, AnimEditingKit.Frame(0, AnimEditingKit.El("head", 1, 2, "top")));
        var sink = new MemoryExportSink();

        var bytes = Write(fx.Scene(), [up, down], sink, out _);

        Assert.Equal(new[] { "mix_up", "mix_down" }, SpineExport.AnimationNames([up, down]));
        using var json = JsonDocument.Parse(bytes);
        Assert.Equal(
            new[] { "mix_up", "mix_down" },
            json.RootElement.GetProperty("animations").EnumerateObject().Select(a => a.Name)
        );
        Assert.Equal(
            new[] { "root", "arm_limb_0", "head_top_0", "ghost_fx_0" },
            json.RootElement.GetProperty("bones").EnumerateArray().Select(b => b.GetProperty("name").GetString())
        );
        var rt = new SpineTestRuntime(json, sink.Files);
        var state = rt.Evaluate("mix_down", 0);
        Near(1, state.Bones["head_top_0"].Tx, 1e-6, "head tx");
        Near(-2, state.Bones["head_top_0"].Ty, 1e-6, "head ty");
        Assert.Null(state.Attachments["arm_limb_0"]);
        Assert.Equal("head-0", state.Attachments["head_top_0"]);
    }

    [Fact]
    public void Write_ReportsTheRunningFrameCountAcrossEveryVariant_InOrder()
    {
        var fx = new Fixture();
        var mix = Fixture.Mix();
        var one = Fixture.Anim("one", AnimFacing.Down, AnimEditingKit.Frame(0, AnimEditingKit.El("head", 1, 2, "top")));
        var seen = new List<int>();

        SpineExport.Write(fx.Scene(), [mix, one], "out.json", new MemoryExportSink(), CancellationToken.None, seen.Add);

        int sum = mix.Frames.Count + one.Frames.Count;
        Assert.Equal(Enumerable.Range(1, sum), seen);
    }

    private static double LatestTime(JsonElement e) =>
        e.ValueKind switch
        {
            JsonValueKind.Object => e.EnumerateObject()
                .Select(p =>
                    p.Name == "time" && p.Value.ValueKind == JsonValueKind.Number ? p.Value.GetDouble() : LatestTime(p.Value)
                )
                .DefaultIfEmpty(0)
                .Max(),
            JsonValueKind.Array => e.EnumerateArray().Select(LatestTime).DefaultIfEmpty(0).Max(),
            _ => 0,
        };

    [Fact]
    public void Write_EndsEveryAnimationAtFrameCountOverFrameRate()
    {
        // Spine takes an animation's duration from its latest key, so the last frame needs a closing key to show for a frame.
        var fx = new Fixture();
        var mix = Fixture.Mix();
        var one = Fixture.Anim("one", AnimFacing.Down, AnimEditingKit.Frame(0, AnimEditingKit.El("head", 1, 2, "top")));
        var sink = new MemoryExportSink();

        var bytes = Write(fx.Scene(), [mix, one], sink, out _);

        using var json = JsonDocument.Parse(bytes);
        var animations = json.RootElement.GetProperty("animations");
        Near(mix.Frames.Count / 30.0, LatestTime(animations.GetProperty("mix")), 1e-6, "mix");
        Near(1 / 30.0, LatestTime(animations.GetProperty("one")), 1e-6, "one");
    }

    [Fact]
    public void Write_RenderedBackThroughTheExportedSkeleton_MatchesTheCompositorWithinTwoPerChannel()
    {
        var fx = new Fixture();
        var v = Fixture.Mix();
        var scene = fx.Scene();
        var sink = new MemoryExportSink();
        var bytes = Write(scene, [v], sink, out _);
        using var json = JsonDocument.Parse(bytes);
        var rt = new SpineTestRuntime(json, sink.Files);
        const int left = -40,
            top = -30,
            width = 80,
            height = 60;
        int covered = 0,
            disagree = 0;

        for (int f = 0; f < v.Frames.Count; f++)
        {
            var render = AnimCompositor.Compose(
                new AnimRenderInput
                {
                    Animation = v,
                    Frame = f,
                    Symbols = scene.Symbols,
                },
                CancellationToken.None
            );
            var expected = new byte[width * height * 4];
            for (int y = 0; y < render.Height; y++)
                Array.Copy(
                    render.Bgra,
                    y * render.Width * 4,
                    expected,
                    ((y - render.OriginY - top) * width - render.OriginX - left) * 4,
                    render.Width * 4
                );
            var actual = rt.Render(rt.Evaluate("mix", f / 30.0), left, top, width, height);
            for (int i = 0; i < expected.Length; i += 4)
            {
                bool e = expected[i + 3] > 0,
                    a = actual[i + 3] > 0;
                if (!e && !a)
                    continue;
                covered++;
                if (e != a)
                {
                    disagree++;
                    continue;
                }
                for (int c = 0; c < 4; c++)
                    Assert.True(
                        Math.Abs(expected[i + c] - actual[i + c]) <= 2,
                        $"frame {f} pixel {i / 4} channel {c}: {expected[i + c]} vs {actual[i + c]}"
                    );
            }
        }

        Assert.True(covered > 1000, $"only {covered} pixels were drawn");
        Assert.True(disagree * 100 <= covered, $"{disagree} of {covered} pixels differ in coverage");
    }

    [Fact]
    public void Write_Cancelled_Throws()
    {
        var fx = new Fixture();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            SpineExport.Write(fx.Scene(), [Fixture.Mix()], "x.json", new MemoryExportSink(), cancelled.Token)
        );
    }

    private static bool HasShear(Animation v) =>
        v
            .Frames.SelectMany(f => f.Elements)
            .Any(e => AnimMatrix.Decompose(e.A, e.B, e.C, e.D) is { } d && Math.Abs(d.SkewDegrees) > 1f);

    private static bool HasMirror(Animation v) =>
        v
            .Frames.SelectMany(f => f.Elements)
            .Any(e => AnimMatrix.Decompose(e.A, e.B, e.C, e.D) is not null && (double)e.A * e.D - (double)e.B * e.C < 0);

    [Fact]
    [Trait("Category", "Corpus")]
    public void Corpus_AVariantWithShearAndANegativeDeterminant_EvaluatesToItsElementMatrices()
    {
        string install = DstCorpus.RequireInstall();
        string animDir = Path.Combine(install, "data", "anim");
        var snapshot = DstCorpus.Snapshot(animDir);
        foreach (string path in Directory.EnumerateFiles(animDir, "*.zip").OrderBy(p => p, StringComparer.Ordinal))
        {
            AnimFile file;
            Animation? variant;
            using (var zip = ZipFile.OpenRead(path))
            {
                if (zip.GetEntry("anim.bin") is not { } animEntry || zip.GetEntry("build.bin") is null)
                    continue;
                try
                {
                    file = AnimBinary.Read(DstCorpus.ReadAll(animEntry));
                }
                catch (Exception)
                {
                    continue;
                }
                variant = file.Animations.FirstOrDefault(a => a.Frames.Count is >= 2 and <= 150 && HasShear(a) && HasMirror(a));
            }
            if (variant is null)
                continue;

            string copy = Path.Combine(DstCorpus.TempDir("spinecorpus"), Path.GetFileName(path));
            File.Copy(path, copy);
            using var copyZip = ZipFile.OpenRead(copy);
            var build = BuildBinary.Read(DstCorpus.ReadAll(copyZip.GetEntry("build.bin")!));
            var source = new DstAnimRenderBench.OneBuild(build, new DstAnimRenderBench.ZipPages(copyZip, build));
            string NameOf(uint h) => file.Names.TryGetName(h, out var n) ? n : $"0x{h:X8}";
            var scene = new AnimExportScene(
                source,
                new HashSet<uint>(),
                new HashSet<uint>(),
                null,
                h => file.Names.TryGetName(h, out var n) ? n : null
            );
            var sink = new MemoryExportSink();
            var bytes = Write(scene, [variant], sink, out var result);
            using var json = JsonDocument.Parse(bytes);
            var rt = new SpineTestRuntime(json, sink.Files);

            AssertMatchesElements(
                rt,
                SpineExport.AnimationNames([variant])[0],
                variant,
                NameOf,
                el => ExpectedAttachment(source, NameOf, el)
            );

            output.WriteLine(
                $"{Path.GetFileName(path)} {variant.Name} facing {variant.Facing}: {variant.Frames.Count} frames, {result.Bones} tracks, {result.Images} images, {result.Misses} misses"
            );
            snapshot.AssertUnchanged();
            return;
        }
        Assert.Fail(
            "no vanilla variant with shear and a negative determinant was found in data/anim zips that hold both anim.bin and build.bin"
        );
    }
}
