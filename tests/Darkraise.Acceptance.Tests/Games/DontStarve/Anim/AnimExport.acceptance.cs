#pragma warning disable CA1859 // helpers return interfaces on purpose
namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;

/// <summary>
/// Independent acceptance tests for the DST animation export (sub-project 6), written from the spec's acceptance statements
/// A6, A7, A9, A16 and A25: framework-surface statements only. Test names start with the statement id.
/// </summary>
public sealed class AnimExportAcceptance
{
    // ---------------------------------------------------------------- fixtures written from the spec, not the plan

    private sealed class Pages(params KtexLevel?[] pages) : IAtlasPages
    {
        public KtexLevel? Page(int index) => (uint)index < (uint)pages.Length ? pages[index] : null;
    }

    private sealed class Symbols(Dictionary<uint, ResolvedSymbol> map) : IAnimSymbolSource
    {
        public ResolvedSymbol? Resolve(uint symbolHash) => map.TryGetValue(symbolHash, out var r) ? r : null;
    }

    private sealed class MemorySink : IExportSink
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

        public Stream Create(string relativePath) => new Capture(this, relativePath);

        private sealed class Capture(MemorySink owner, string path) : MemoryStream
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    owner.Files[path] = ToArray();
                base.Dispose(disposing);
            }
        }
    }

    private const int PageSize = 64;

    private static readonly string[] SymbolNames = ["red", "green", "blue", "ghost"];
    private static readonly string[] LayerNames = ["front", "mid", "back"];

    private static uint H(string name) => KleiHash.Of(name);

    private static readonly Dictionary<uint, string> NameTable = SymbolNames.Concat(LayerNames).ToDictionary(H, n => n);

    /// <summary>One 64 x 64 page of five flat-coloured rectangles and a build whose symbol frames cut them out at their own size.</summary>
    private static (BuildFile Build, KtexLevel Page) ArtBuild()
    {
        var px = new byte[PageSize * PageSize * 4];
        void Fill(int x0, int y0, int x1, int y1, byte r, byte g, byte b, byte a)
        {
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = (y * PageSize + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = (r, g, b, a);
            }
        }
        Fill(0, 0, 20, 10, 255, 0, 0, 255);
        Fill(32, 0, 48, 16, 0, 200, 0, 255);
        Fill(32, 16, 56, 28, 0, 120, 200, 255);
        Fill(0, 32, 14, 62, 0, 0, 255, 255);
        // Premultiplied storage of the straight colour (200, 100, 50) at alpha 128.
        Fill(32, 32, 52, 50, 100, 50, 25, 128);

        var build = new BuildFile { Name = "art" };
        void Frame(string symbol, uint number, int tx0, int ty0, int tx1, int ty1, float cx, float cy)
        {
            uint hash = H(symbol);
            var sym = build.Symbols.FirstOrDefault(s => s.NameHash == hash);
            if (sym is null)
            {
                sym = new BuildSymbol { NameHash = hash };
                build.Symbols.Add(sym);
            }
            float w = tx1 - tx0,
                h = ty1 - ty0;
            float l = cx - w / 2,
                r = cx + w / 2,
                t = cy - h / 2,
                b = cy + h / 2;
            float u0 = tx0 / (float)PageSize,
                u1 = tx1 / (float)PageSize,
                vTop = 1 - ty0 / (float)PageSize,
                vBot = 1 - ty1 / (float)PageSize;
            sym.Frames.Add(
                new BuildSymbolFrame
                {
                    FrameNumber = number,
                    Duration = 1,
                    X = cx,
                    Y = cy,
                    Width = w,
                    Height = h,
                    VertexStart = (uint)build.Vertices.Count,
                    VertexCount = 6,
                }
            );
            build.Vertices.AddRange([
                new BuildVertex(l, t, 0, u0, vTop, 0),
                new BuildVertex(r, t, 0, u1, vTop, 0),
                new BuildVertex(l, b, 0, u0, vBot, 0),
                new BuildVertex(r, t, 0, u1, vTop, 0),
                new BuildVertex(r, b, 0, u1, vBot, 0),
                new BuildVertex(l, b, 0, u0, vBot, 0),
            ]);
        }
        Frame("red", 0, 0, 0, 20, 10, 3, -4);
        Frame("green", 0, 32, 0, 48, 16, 0, 0);
        Frame("green", 1, 32, 16, 56, 28, 5, 2);
        Frame("blue", 0, 0, 32, 14, 62, -2, 6);
        Frame("ghost", 0, 32, 32, 52, 50, -6, -3);
        build.AtlasNames.Add("atlas-0.tex");
        return (build, new KtexLevel(PageSize, PageSize, px));
    }

    private static IAnimSymbolSource ArtSource(BuildFile build, KtexLevel page)
    {
        var pages = new Pages(page);
        return new Symbols(build.Symbols.ToDictionary(s => s.NameHash, s => new ResolvedSymbol(build, s, pages, "art")));
    }

    private static AnimElement El(
        string symbol,
        uint symbolFrame,
        string layer,
        float a,
        float b,
        float c,
        float d,
        float tx,
        float ty
    ) => new(H(symbol), symbolFrame, H(layer), a, b, c, d, tx, ty, 0);

    private static AnimFrame Frame(params AnimElement[] elements)
    {
        var f = new AnimFrame
        {
            X = -50,
            Y = -50,
            Width = 100,
            Height = 100,
        };
        f.Elements.AddRange(elements);
        return f;
    }

    /// <summary>"dance": 24 fps, three frames with shear, a mirrored element, a negative determinant, a symbol-frame change, an absent
    /// track, two elements of one symbol and layer, and a layer that interleaves with others.</summary>
    private static Animation Dance()
    {
        var anim = new Animation
        {
            Name = "dance",
            Facing = AnimFacing.Down,
            BankHash = H("art"),
            FrameRate = 24,
        };
        anim.Frames.Add(
            Frame(
                El("green", 0, "front", 0.8f, 0.35f, -0.2f, 1.1f, 10, -5),
                El("red", 0, "mid", -1, 0, 0, 1, -8, 3),
                El("blue", 0, "back", 0.9f, 0.3f, 0.5f, -0.7f, 2.21f, 7.37f),
                El("ghost", 0, "mid", 1, 0, 0, 1, 0, -12)
            )
        );
        anim.Frames.Add(
            Frame(
                El("red", 0, "mid", -1, 0, 0, 1, -6, 4),
                El("green", 1, "front", 0.8f, 0.35f, -0.2f, 1.1f, 12, -4),
                El("ghost", 0, "mid", 1, 0, 0, 1, 0, -12)
            )
        );
        anim.Frames.Add(
            Frame(
                El("green", 0, "front", 0.866f, 0.5f, -0.5f, 0.866f, 0, 0),
                El("blue", 0, "back", 0.9f, 0.3f, 0.5f, -0.7f, 2.21f, 7.37f),
                El("red", 0, "mid", -1, 0, 0, 1, -8, 3),
                El("red", 0, "mid", 1, 0, 0, 1.2f, 15, 15)
            )
        );
        return anim;
    }

    private static AnimExportScene SceneOf(IAnimSymbolSource source, Func<uint, string?>? names = null) =>
        new(source, new HashSet<uint>(), new HashSet<uint>(), null, names ?? (h => NameTable.GetValueOrDefault(h)));

    private static (AnimExportScene Scene, Animation Anim, BuildFile Build) DanceRig()
    {
        var (build, page) = ArtBuild();
        return (SceneOf(ArtSource(build, page)), Dance(), build);
    }

    // ---------------------------------------------------------------- a Spine 4.2 evaluator written from Spine's documentation

    private sealed record SpineBone(
        string Name,
        string? Parent,
        double X,
        double Y,
        double Rotation,
        double ScaleX,
        double ScaleY,
        double ShearX,
        double ShearY
    );

    private readonly record struct Mat(double A, double B, double C, double D, double Wx, double Wy);

    private sealed class SpinePose
    {
        public required Dictionary<string, Mat> World { get; init; }
        public required Dictionary<string, string?> Attachment { get; init; }
        public required List<string> DrawOrder { get; init; }
    }

    private static double Num(JsonElement o, string name, double fallback) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetDouble()
            : fallback;

    private static IEnumerable<JsonElement> Keys(JsonElement owner, string timeline) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(timeline, out var arr) ? arr.EnumerateArray() : [];

    /// <summary>The last key at or before <paramref name="t"/>, or null: a stepped timeline holds its key.</summary>
    private static JsonElement? KeyAt(IEnumerable<JsonElement> keys, double t)
    {
        JsonElement? best = null;
        foreach (var k in keys)
            if (Num(k, "time", 0) <= t + 1e-3)
                best = k;
        return best;
    }

    private static SpinePose Evaluate(JsonElement root, string animation, double t)
    {
        var bones = root.GetProperty("bones")
            .EnumerateArray()
            .Select(b => new SpineBone(
                b.GetProperty("name").GetString()!,
                b.TryGetProperty("parent", out var p) ? p.GetString() : null,
                Num(b, "x", 0),
                Num(b, "y", 0),
                Num(b, "rotation", 0),
                Num(b, "scaleX", 1),
                Num(b, "scaleY", 1),
                Num(b, "shearX", 0),
                Num(b, "shearY", 0)
            ))
            .ToList();
        var slots = root.GetProperty("slots").EnumerateArray().ToList();
        var anim = root.GetProperty("animations").GetProperty(animation);

        var world = new Dictionary<string, Mat>();
        foreach (var bone in bones)
        {
            double x = bone.X,
                y = bone.Y,
                rot = bone.Rotation,
                sx = bone.ScaleX,
                sy = bone.ScaleY,
                shx = bone.ShearX,
                shy = bone.ShearY;
            if (anim.TryGetProperty("bones", out var bt) && bt.TryGetProperty(bone.Name, out var tl))
            {
                if (KeyAt(Keys(tl, "translate"), t) is { } tr)
                    (x, y) = (x + Num(tr, "x", 0), y + Num(tr, "y", 0));
                if (KeyAt(Keys(tl, "rotate"), t) is { } ro)
                    rot += Num(ro, "value", 0);
                if (KeyAt(Keys(tl, "scale"), t) is { } sc)
                    (sx, sy) = (sx * Num(sc, "x", 1), sy * Num(sc, "y", 1));
                if (KeyAt(Keys(tl, "shear"), t) is { } sh)
                    (shx, shy) = (shx + Num(sh, "x", 0), shy + Num(sh, "y", 0));
            }
            double rad = Math.PI / 180;
            double la = Math.Cos((rot + shx) * rad) * sx,
                lb = Math.Cos((rot + 90 + shy) * rad) * sy,
                lc = Math.Sin((rot + shx) * rad) * sx,
                ld = Math.Sin((rot + 90 + shy) * rad) * sy;
            var p = bone.Parent is null ? new Mat(1, 0, 0, 1, 0, 0) : world[bone.Parent];
            world[bone.Name] = new Mat(
                p.A * la + p.B * lc,
                p.A * lb + p.B * ld,
                p.C * la + p.D * lc,
                p.C * lb + p.D * ld,
                p.A * x + p.B * y + p.Wx,
                p.C * x + p.D * y + p.Wy
            );
        }

        var attachment = new Dictionary<string, string?>();
        for (int i = 0; i < slots.Count; i++)
        {
            string name = slots[i].GetProperty("name").GetString()!;
            string? shown =
                slots[i].TryGetProperty("attachment", out var setup) && setup.ValueKind == JsonValueKind.String
                    ? setup.GetString()
                    : null;
            if (
                anim.TryGetProperty("slots", out var st)
                && st.TryGetProperty(name, out var slotTl)
                && KeyAt(Keys(slotTl, "attachment"), t) is { } key
            )
                shown = key.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            attachment[name] = shown;
        }

        // Spine's draw order timeline: offsets move the listed slots, the rest keep their setup order around them.
        int count = slots.Count;
        int[] order = Enumerable.Range(0, count).ToArray();
        if (KeyAt(Keys(anim, "drawOrder"), t) is { } dok && dok.TryGetProperty("offsets", out var offsets))
        {
            var list = offsets.EnumerateArray().ToList();
            var drawOrder = Enumerable.Repeat(-1, count).ToArray();
            var unchanged = new int[count - list.Count];
            int original = 0,
                unchangedIndex = 0;
            foreach (var entry in list)
            {
                int slotIndex = slots.FindIndex(s => s.GetProperty("name").GetString() == entry.GetProperty("slot").GetString());
                while (original != slotIndex)
                    unchanged[unchangedIndex++] = original++;
                drawOrder[original + (int)Num(entry, "offset", 0)] = original++;
            }
            while (original < count)
                unchanged[unchangedIndex++] = original++;
            for (int i = count - 1; i >= 0; i--)
                if (drawOrder[i] == -1)
                    drawOrder[i] = unchanged[--unchangedIndex];
            order = drawOrder;
        }

        return new SpinePose
        {
            World = world,
            Attachment = attachment,
            DrawOrder = order.Select(i => slots[i].GetProperty("name").GetString()!).ToList(),
        };
    }

    private static string TrackName(AnimExportScene scene, AnimElement e, int k)
    {
        string Name(uint h) => scene.NameOf(h) ?? string.Create(CultureInfo.InvariantCulture, $"0x{h:X8}");
        return string.Create(CultureInfo.InvariantCulture, $"{Name(e.SymbolHash)}_{Name(e.LayerHash)}_{k}");
    }

    /// <summary>The track (bone and slot) name of each element of a frame: symbol, layer, and which occurrence of that pair it is.</summary>
    private static List<string> TracksOf(AnimExportScene scene, AnimFrame frame)
    {
        var seen = new Dictionary<(uint, uint), int>();
        var tracks = new List<string>();
        foreach (var e in frame.Elements)
        {
            seen.TryGetValue((e.SymbolHash, e.LayerHash), out int k);
            seen[(e.SymbolHash, e.LayerHash)] = k + 1;
            tracks.Add(TrackName(scene, e, k));
        }
        return tracks;
    }

    private static (JsonElement Root, MemorySink Sink, JsonDocument Doc) ExportSpine(
        AnimExportScene scene,
        IReadOnlyList<Animation> variants,
        string stem
    )
    {
        var sink = new MemorySink();
        SpineExport.Write(scene, variants, stem + ".json", sink, CancellationToken.None);
        var doc = JsonDocument.Parse(sink.Files[stem + ".json"]);
        return (doc.RootElement, sink, doc);
    }

    private static void AssertWorld(Mat got, AnimElement e, string what)
    {
        // The Y flip is a conjugation: x' = a·x + c·y + tx, y' = b·x + d·y + ty becomes, with y negated on both sides,
        // x' = a·x - c·y + tx, y' = -b·x + d·y - ty. Spine's matrix is [[a b] [c d]] on a column vector.
        Assert.True(Math.Abs(got.A - e.A) <= 1e-4, $"{what}: a {got.A} vs {e.A}");
        Assert.True(Math.Abs(got.B - -e.C) <= 1e-4, $"{what}: b {got.B} vs {-e.C}");
        Assert.True(Math.Abs(got.C - -e.B) <= 1e-4, $"{what}: c {got.C} vs {-e.B}");
        Assert.True(Math.Abs(got.D - e.D) <= 1e-4, $"{what}: d {got.D} vs {e.D}");
        Assert.True(Math.Abs(got.Wx - e.Tx) <= 1e-3, $"{what}: tx {got.Wx} vs {e.Tx}");
        Assert.True(Math.Abs(got.Wy - -e.Ty) <= 1e-3, $"{what}: ty {got.Wy} vs {-e.Ty}");
    }

    // ---------------------------------------------------------------- A6

    private static void CheckSpineMatchesAnimation(AnimExportScene scene, Animation v, JsonElement root, string animation)
    {
        Assert.Equal("4.2.00", root.GetProperty("skeleton").GetProperty("spine").GetString());
        var allTracks = root.GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("name").GetString()!).ToList();
        for (int i = 0; i < v.Frames.Count; i++)
        {
            double t = i / (double)v.FrameRate;
            var frame = v.Frames[i];
            var pose = Evaluate(root, animation, t);
            var tracks = TracksOf(scene, frame);
            for (int e = 0; e < frame.Elements.Count; e++)
            {
                Assert.True(pose.World.ContainsKey(tracks[e]), $"frame {i}: no bone {tracks[e]}");
                AssertWorld(pose.World[tracks[e]], frame.Elements[e], $"frame {i} element {e} ({tracks[e]})");
                Assert.NotNull(pose.Attachment[tracks[e]]);
            }
            foreach (string track in allTracks.Except(tracks))
                Assert.Null(pose.Attachment[track]);

            // Element 0 is front-most, so the back-to-front draw order of the shown slots is the elements reversed.
            var shown = pose.DrawOrder.Where(s => pose.Attachment[s] is not null).ToList();
            Assert.Equal(Enumerable.Reverse(tracks).ToList(), shown);
        }
    }

    [Fact]
    public void A6_fixture_with_shear_mirror_and_negative_determinant_evaluates_to_the_element_matrices()
    {
        var (scene, anim, _) = DanceRig();
        var (root, _, doc) = ExportSpine(scene, [anim], "dance");
        using (doc)
            CheckSpineMatchesAnimation(scene, anim, root, SpineExport.AnimationNames([anim])[0]);
    }

    private sealed class ZipPages(ZipArchive zip, BuildFile build) : IAtlasPages
    {
        private readonly Dictionary<int, KtexLevel?> _cache = [];

        public KtexLevel? Page(int index)
        {
            if (_cache.TryGetValue(index, out var hit))
                return hit;
            KtexLevel? level = null;
            if (index >= 0 && index < build.AtlasNames.Count && zip.GetEntry(build.AtlasNames[index]) is { } entry)
            {
                var file = KtexFile.Parse(DstCorpus.ReadAll(entry));
                var mip = file.Mips[0];
                level = new KtexLevel(mip.Width, mip.Height, file.Decode(0, KtexAlpha.Premultiplied));
            }
            return _cache[index] = level;
        }
    }

    [Fact]
    [Trait("Category", "Corpus")]
    public void A6_vanilla_abigail_attack1_pre_with_shear_and_negative_determinants_evaluates_to_the_element_matrices()
    {
        string install = DstCorpus.RequireInstall();
        using var zip = ZipFile.OpenRead(Path.Combine(install, "data", "anim", "abigail_attack_fx.zip"));
        var animFile = AnimBinary.Read(DstCorpus.ReadAll(zip.GetEntry("anim.bin")!));
        var build = BuildBinary.Read(DstCorpus.ReadAll(zip.GetEntry("build.bin")!));
        var v = animFile.Animations.First(a => a.Name == "attack1_pre");

        int negative = 0,
            sheared = 0;
        foreach (var e in v.Frames.SelectMany(f => f.Elements))
        {
            double l1 = Math.Sqrt((double)e.A * e.A + (double)e.B * e.B),
                l2 = Math.Sqrt((double)e.C * e.C + (double)e.D * e.D);
            Assert.True(l1 > 1e-6, "the chosen fixture has a degenerate element");
            if ((double)e.A * e.D - (double)e.B * e.C < 0)
                negative++;
            if (Math.Abs((double)e.A * e.C + (double)e.B * e.D) / (l1 * l2) > 0.05)
                sheared++;
        }
        Assert.True(negative > 0 && sheared > 0, "the chosen fixture must hold shear and a negative determinant");

        var names = new Dictionary<uint, string>();
        foreach (var kv in animFile.Names.Entries.Concat(build.Names.Entries))
            names.TryAdd(kv.Key, kv.Value);
        var pages = new ZipPages(zip, build);
        var scene = SceneOf(
            new Symbols(build.Symbols.ToDictionary(s => s.NameHash, s => new ResolvedSymbol(build, s, pages, "abigail"))),
            h => names.GetValueOrDefault(h)
        );
        foreach (var e in v.Frames.SelectMany(f => f.Elements))
            Assert.NotNull(scene.Symbols.Resolve(e.SymbolHash));

        var (root, _, doc) = ExportSpine(scene, [v], "attack1_pre");
        using (doc)
            CheckSpineMatchesAnimation(scene, v, root, SpineExport.AnimationNames([v])[0]);
    }

    // ---------------------------------------------------------------- A7

    [Fact]
    public void A7_spine_export_writes_one_straight_alpha_png_per_symbol_frame_used_and_names_resolve()
    {
        var (build, page) = ArtBuild();
        var scene = SceneOf(ArtSource(build, page));
        var dance = Dance();
        var sideways = Dance();
        sideways.Facing = AnimFacing.Left | AnimFacing.Right;
        var (root, sink, doc) = ExportSpine(scene, [dance, sideways], "bank");
        using (doc)
        {
            // Five symbol frames are shown across the frames: green 0 and 1, red 0, blue 0 and ghost 0.
            var images = sink
                .Files.Keys.Where(k => k.EndsWith(".png", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .ToList();
            Assert.Equal(
                new[]
                {
                    "images/blue/blue-0.png",
                    "images/ghost/ghost-0.png",
                    "images/green/green-0.png",
                    "images/green/green-1.png",
                    "images/red/red-0.png",
                },
                images
            );
            Assert.Equal("./images/", root.GetProperty("skeleton").GetProperty("images").GetString());

            var expectedSize = new Dictionary<string, (int W, int H)>
            {
                ["blue-0"] = (14, 30),
                ["ghost-0"] = (20, 18),
                ["green-0"] = (16, 16),
                ["green-1"] = (24, 12),
                ["red-0"] = (20, 10),
            };
            foreach (string image in images)
            {
                var png = Png.Decode(sink.Files[image]);
                string name = Path.GetFileNameWithoutExtension(image);
                Assert.Equal(expectedSize[name], (png.Width, png.Height));
            }
            var ghost = Png.Decode(sink.Files["images/ghost/ghost-0.png"]);
            for (int y = 0; y < ghost.Height; y++)
            for (int x = 0; x < ghost.Width; x++)
            {
                // The page stores (100, 50, 25) at alpha 128, which is the straight colour (200, 100, 50).
                Assert.InRange(ghost.SampleAt(x, y, 0), 199, 201);
                Assert.InRange(ghost.SampleAt(x, y, 1), 99, 101);
                Assert.InRange(ghost.SampleAt(x, y, 2), 49, 51);
                Assert.Equal(128, ghost.SampleAt(x, y, 3));
            }
            var red = Png.Decode(sink.Files["images/red/red-0.png"]);
            Assert.Equal(
                (255, 0, 0, 255),
                (red.SampleAt(3, 3, 0), red.SampleAt(3, 3, 1), red.SampleAt(3, 3, 2), red.SampleAt(3, 3, 3))
            );

            var skins = root.GetProperty("skins").EnumerateArray().ToList();
            Assert.Single(skins);
            Assert.Equal("default", skins[0].GetProperty("name").GetString());
            var skinAttachments = skins[0].GetProperty("attachments");
            int attachmentCount = 0;
            foreach (var slot in skinAttachments.EnumerateObject())
            foreach (var attachment in slot.Value.EnumerateObject())
            {
                attachmentCount++;
                string path = attachment.Value.GetProperty("path").GetString()!;
                Assert.Contains("images/" + path + ".png", sink.Files.Keys);
            }
            Assert.True(attachmentCount >= 5);

            // Every attachment an animation shows sits under the default skin of its slot.
            foreach (var animation in root.GetProperty("animations").EnumerateObject())
            {
                if (!animation.Value.TryGetProperty("slots", out var slotTimelines))
                    continue;
                foreach (var slot in slotTimelines.EnumerateObject())
                foreach (var key in slot.Value.GetProperty("attachment").EnumerateArray())
                    if (key.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                        Assert.True(skinAttachments.GetProperty(slot.Name).TryGetProperty(n.GetString()!, out _));
            }

            var bones = root.GetProperty("bones").EnumerateArray().Select(b => b.GetProperty("name").GetString()!).ToList();
            var slotNames = root.GetProperty("slots").EnumerateArray().Select(b => b.GetProperty("name").GetString()!).ToList();
            var animationNames = root.GetProperty("animations").EnumerateObject().Select(a => a.Name).ToList();
            Assert.Equal(bones.Count, bones.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(slotNames.Count, slotNames.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(2, animationNames.Count);
            Assert.Equal(animationNames.Count, animationNames.Distinct(StringComparer.Ordinal).Count());
        }
    }

    // ---------------------------------------------------------------- A25

    private static byte[] RenderSpineFrame(JsonElement root, MemorySink sink, string animation, double t, AnimRender reference)
    {
        var pose = Evaluate(root, animation, t);
        var slotBones = root.GetProperty("slots")
            .EnumerateArray()
            .ToDictionary(s => s.GetProperty("name").GetString()!, s => s.GetProperty("bone").GetString()!);
        var skin = root.GetProperty("skins")[0].GetProperty("attachments");
        int w = reference.Width,
            h = reference.Height;
        var acc = new double[w * h * 4];
        foreach (string slot in pose.DrawOrder)
        {
            if (pose.Attachment[slot] is not { } name)
                continue;
            var att = skin.GetProperty(slot).GetProperty(name);
            var png = Png.Decode(sink.Files["images/" + att.GetProperty("path").GetString() + ".png"]);
            double ax = Num(att, "x", 0),
                ay = Num(att, "y", 0),
                aw = Num(att, "width", png.Width),
                ah = Num(att, "height", png.Height);
            var m = pose.World[slotBones[slot]];
            double det = m.A * m.D - m.B * m.C;
            if (Math.Abs(det) < 1e-12)
                continue;
            for (int py = 0; py < h; py++)
            for (int px = 0; px < w; px++)
            {
                // The canvas is y-down model pixels; Spine y points up.
                double sx = px + 0.5 - reference.OriginX,
                    sy = -(py + 0.5 - reference.OriginY);
                double dx = sx - m.Wx,
                    dy = sy - m.Wy;
                double lx = (m.D * dx - m.B * dy) / det,
                    ly = (-m.C * dx + m.A * dy) / det;
                double u = lx - ax,
                    v = ly - ay;
                if (u < -aw / 2 || u >= aw / 2 || v <= -ah / 2 || v > ah / 2)
                    continue;
                int ix = Math.Clamp((int)Math.Floor((u + aw / 2) / aw * png.Width), 0, png.Width - 1),
                    iy = Math.Clamp((int)Math.Floor((ah / 2 - v) / ah * png.Height), 0, png.Height - 1);
                double a = png.SampleAt(ix, iy, 3) / 255.0;
                int o = (py * w + px) * 4;
                double inv = 1 - a;
                acc[o + 2] = png.SampleAt(ix, iy, 0) / 255.0 * a + acc[o + 2] * inv;
                acc[o + 1] = png.SampleAt(ix, iy, 1) / 255.0 * a + acc[o + 1] * inv;
                acc[o] = png.SampleAt(ix, iy, 2) / 255.0 * a + acc[o] * inv;
                acc[o + 3] = a + acc[o + 3] * inv;
            }
        }
        return acc.Select(d => (byte)Math.Clamp((int)Math.Round(d * 255), 0, 255)).ToArray();
    }

    [Fact]
    public void A25_the_exported_spine_skeleton_rendered_by_regions_matches_the_compositor_within_2_per_channel()
    {
        var (scene, anim, _) = DanceRig();
        var (root, sink, doc) = ExportSpine(scene, [anim], "dance");
        using (doc)
        {
            string animation = SpineExport.AnimationNames([anim])[0];
            for (int i = 0; i < anim.Frames.Count; i++)
            {
                var reference = AnimCompositor.Compose(
                    new AnimRenderInput
                    {
                        Animation = anim,
                        Frame = i,
                        Symbols = scene.Symbols,
                        Scale = 1f,
                    },
                    CancellationToken.None
                );
                Assert.True(reference.Width > 0 && reference.Height > 0);
                byte[] mine = RenderSpineFrame(root, sink, animation, i / (double)anim.FrameRate, reference);
                int covered = 0,
                    worst = 0;
                for (int p = 0; p < reference.Bgra.Length; p++)
                {
                    worst = Math.Max(worst, Math.Abs(mine[p] - reference.Bgra[p]));
                    if (p % 4 == 3 && reference.Bgra[p] > 0)
                        covered++;
                }
                Assert.True(covered > 200, $"frame {i} draws almost nothing");
                Assert.True(worst <= 2, $"frame {i}: the region render differs from the compositor by {worst}");
            }
        }
    }

    // ---------------------------------------------------------------- A9

    private static byte[] UnPackBits(ReadOnlySpan<byte> source, int rowBytes)
    {
        var row = new byte[rowBytes];
        int s = 0,
            d = 0;
        while (d < rowBytes)
        {
            sbyte n = unchecked((sbyte)source[s++]);
            if (n >= 0)
            {
                for (int i = 0; i <= n && d < rowBytes; i++)
                    row[d++] = source[s++];
            }
            else if (n != -128)
            {
                byte value = source[s++];
                for (int i = 0; i < 1 - n && d < rowBytes; i++)
                    row[d++] = value;
            }
        }
        return row;
    }

    /// <summary>One plane of a PSD channel block: a compression word, then raw bytes or per-row byte counts and PackBits rows.</summary>
    private static byte[] ReadPlane(ReadOnlySpan<byte> block, int width, int height)
    {
        int compression = BinaryPrimitives.ReadUInt16BigEndian(block);
        var plane = new byte[width * height];
        if (compression == 0)
        {
            block.Slice(2, plane.Length).CopyTo(plane);
            return plane;
        }
        Assert.Equal(1, compression);
        int pos = 2 + height * 2;
        for (int y = 0; y < height; y++)
        {
            int rowLength = BinaryPrimitives.ReadUInt16BigEndian(block[(2 + y * 2)..]);
            UnPackBits(block.Slice(pos, rowLength), width).CopyTo(plane, y * width);
            pos += rowLength;
        }
        return plane;
    }

    private static byte[] ReadMerged(byte[] file, int width, int height, int channels)
    {
        int pos = 26;
        for (int section = 0; section < 3; section++)
            pos += 4 + (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(pos));
        int compression = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(pos));
        pos += 2;
        var planes = new byte[channels][];
        if (compression == 0)
        {
            for (int c = 0; c < channels; c++)
            {
                planes[c] = file.AsSpan(pos, width * height).ToArray();
                pos += width * height;
            }
        }
        else
        {
            Assert.Equal(1, compression);
            int counts = pos;
            pos += channels * height * 2;
            for (int c = 0; c < channels; c++)
            {
                planes[c] = new byte[width * height];
                for (int y = 0; y < height; y++)
                {
                    int rowLength = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(counts + (c * height + y) * 2));
                    UnPackBits(file.AsSpan(pos, rowLength), width).CopyTo(planes[c], y * width);
                    pos += rowLength;
                }
            }
        }
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            rgba[i * 4] = planes[0][i];
            rgba[i * 4 + 1] = planes[1][i];
            rgba[i * 4 + 2] = planes[2][i];
            rgba[i * 4 + 3] = channels > 3 ? planes[3][i] : (byte)255;
        }
        return rgba;
    }

    private static string Describe(PsdNode node) =>
        node.IsGroup ? $"{node.Record.Name}[{string.Join(",", node.Children.Select(Describe))}]" : node.Record.Name;

    [Fact]
    public void A9_layered_psd_has_one_named_layer_per_element_in_runs_front_most_on_top_and_flattens_to_the_merged_image()
    {
        var (scene, anim, _) = DanceRig();
        var (doc, refusal) = AnimPsdExport.Build(scene, anim, 0, new AnimExportSize(1f, null), CancellationToken.None);
        Assert.Null(refusal);
        Assert.NotNull(doc);
        using var stream = new MemoryStream();
        PsdWriter.Write(stream, doc);
        byte[] file = stream.ToArray();

        var structure = PsdReader.ReadStructure(file);
        Assert.Equal(doc.Size, structure.Size);
        var nodes = PsdLayerTree.Build(structure.Layers);
        // The tree is the file's bottom-to-top order; a Layers panel lists the reverse.
        var topToBottom = nodes.Reverse().Select(Describe).ToList();
        // Frame 0, front-most first: green (front), red (mid), blue (back), ghost (mid): the two "mid" runs stay two groups.
        Assert.Equal(new[] { "front[green-0]", "mid[red-0]", "back[blue-0]", "mid[ghost-0]" }, topToBottom);

        int w = structure.Size.Width,
            h = structure.Size.Height;
        var flat = new double[w * h * 4];
        foreach (var record in structure.Layers.Where(r => !r.IsGroupStart && r.Section == PsdSectionKind.Layer))
        {
            var b = record.Bounds;
            if (b.Width == 0 || b.Height == 0)
                continue;
            var planes = new Dictionary<short, byte[]>();
            long offset = record.ChannelDataOffset;
            foreach (var channel in record.Channels)
            {
                planes[channel.Id] = ReadPlane(file.AsSpan((int)offset, (int)channel.Length), b.Width, b.Height);
                offset += channel.Length;
            }
            for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
            {
                int cx = b.X + x,
                    cy = b.Y + y;
                if ((uint)cx >= (uint)w || (uint)cy >= (uint)h)
                    continue;
                double a = planes[-1][y * b.Width + x] / 255.0;
                int o = (cy * w + cx) * 4;
                double inv = 1 - a;
                for (int c = 0; c < 3; c++)
                    flat[o + c] = planes[(short)c][y * b.Width + x] / 255.0 * a + flat[o + c] * inv;
                flat[o + 3] = a + flat[o + 3] * inv;
            }
        }
        // Layers are listed bottom-to-top in the file, so drawing them in file order stacks the last one on top.
        byte[] merged = ReadMerged(file, w, h, structure.Channels);
        int worst = 0,
            opaque = 0;
        string where = "";
        for (int i = 0; i < w * h; i++)
        {
            double a = merged[i * 4 + 3] / 255.0;
            if (merged[i * 4 + 3] > 0)
                opaque++;
            double dA = Math.Abs(Math.Round(flat[i * 4 + 3] * 255) - merged[i * 4 + 3]);
            if (dA > worst)
                where = FormattableString.Invariant(
                    $"alpha at {i % w},{i / w}: flat {flat[i * 4 + 3] * 255} merged {merged[i * 4 + 3]}"
                );
            worst = Math.Max(worst, (int)dA);
            for (int c = 0; c < 3; c++)
            {
                double dC = Math.Abs(Math.Round(flat[i * 4 + c] * 255) - Math.Round(merged[i * 4 + c] * a));
                if (dC > worst)
                    where = FormattableString.Invariant(
                        $"c{c} at {i % w},{i / w}: flat {flat[i * 4 + c] * 255} merged {merged[i * 4 + c] * a}"
                    );
                worst = Math.Max(worst, (int)dC);
            }
        }
        Assert.True(opaque > 200, "the merged image draws almost nothing");
        Assert.True(worst <= 2, $"flattening the layers differs from the merged image by {worst} ({where})");
    }

    // ---------------------------------------------------------------- A16

    private static (AnimExportScene Scene, Animation Anim) Sized(string symbol, float a, float d)
    {
        var (build, page) = ArtBuild();
        var v = new Animation
        {
            Name = "big",
            Facing = AnimFacing.Down,
            BankHash = H("art"),
            FrameRate = 30,
        };
        v.Frames.Add(Frame(El(symbol, 0, "front", a, 0, 0, d, 0, 0)));
        return (SceneOf(ArtSource(build, page)), v);
    }

    [Fact]
    public void A16_a_scaled_canvas_edge_over_4096_is_refused_and_max_dimension_fits_the_target()
    {
        // red is 20 x 10 about (3, -4): at 306 x 300 it spans 6,120 x 3,000 pixels.
        var (scene, huge) = Sized("red", 306, 300);
        var bounds = AnimExportBounds.Measure(scene, [huge], CancellationToken.None);
        var (plan, refusal) = bounds.Plan(huge, [0], new AnimExportSize(1f, null));
        Assert.Null(plan);
        Assert.Equal("The export would be 6,120 × 3,000 pixels; the largest edge allowed is 4,096. Lower the scale.", refusal);

        var (half, halfRefusal) = bounds.Plan(huge, [0], new AnimExportSize(0.5f, null));
        Assert.Null(halfRefusal);
        Assert.Equal((3060, 1500), (half!.Width, half.Height));

        var (fitted, fitRefusal) = bounds.Plan(huge, [0], new AnimExportSize(1f, 1024));
        Assert.Null(fitRefusal);
        Assert.InRange(Math.Max(fitted!.Width, fitted.Height), 1023, 1024);
        Assert.True(fitted.Width >= fitted.Height);

        // green is 16 x 16 about (0, 0): a matrix of 256 x 1 makes it exactly 4,096 x 16, which is allowed.
        var (scene2, wide) = Sized("green", 256, 1);
        var bounds2 = AnimExportBounds.Measure(scene2, [wide], CancellationToken.None);
        var (exact, exactRefusal) = bounds2.Plan(wide, [0], new AnimExportSize(1f, null));
        Assert.Null(exactRefusal);
        Assert.Equal((4096, 16), (exact!.Width, exact.Height));

        var (scene3, wider) = Sized("green", 256.0625f, 1);
        var (over, overRefusal) = AnimExportBounds
            .Measure(scene3, [wider], CancellationToken.None)
            .Plan(wider, [0], new AnimExportSize(1f, null));
        Assert.Null(over);
        Assert.Equal("The export would be 4,098 × 16 pixels; the largest edge allowed is 4,096. Lower the scale.", overRefusal);

        // The limit applies after scaling: 2,048 wide at scale 2 is 4,096, at 2.5 it is 5,120.
        var (scene4, half2) = Sized("green", 128, 1);
        var bounds4 = AnimExportBounds.Measure(scene4, [half2], CancellationToken.None);
        Assert.Null(bounds4.Plan(half2, [0], new AnimExportSize(2f, null)).Refusal);
        Assert.Equal(
            "The export would be 5,120 × 40 pixels; the largest edge allowed is 4,096. Lower the scale.",
            bounds4.Plan(half2, [0], new AnimExportSize(2.5f, null)).Refusal
        );
    }
}
