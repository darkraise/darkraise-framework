namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Globalization;
using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging.Primitives;

public sealed class AnimPsdExportTests(ITestOutputHelper output)
{
    private const string NothingToExport = "Nothing to export: the chosen frames draw nothing.";

    private static readonly Dictionary<uint, string> Known = new[]
    {
        "red",
        "blue",
        "white",
        "nopage",
        "wide",
        "fx",
        "body",
    }.ToDictionary(n => KleiHash.Of(n));

    private sealed class Pages(params KtexLevel?[] pages) : IAtlasPages
    {
        public KtexLevel? Page(int index) => index < pages.Length ? pages[index] : null;
    }

    private sealed class MapSource(Dictionary<uint, ResolvedSymbol> map) : IAnimSymbolSource
    {
        public ResolvedSymbol? Resolve(uint symbolHash) => map.TryGetValue(symbolHash, out var r) ? r : null;
    }

    private static AnimExportScene NewScene(bool named = true, IReadOnlySet<uint>? hiddenLayers = null, ColourCube? cube = null)
    {
        var map = new Dictionary<uint, ResolvedSymbol>();
        void Add(string name, float w, float h, params KtexLevel?[] pages)
        {
            var (build, symbol) = AnimCompositorTests.Quad(name, w, h);
            map[symbol.NameHash] = new ResolvedSymbol(build, symbol, new Pages(pages), name);
        }
        Add("red", 4, 4, AnimCompositorTests.Solid(255, 0, 0));
        Add("blue", 4, 4, AnimCompositorTests.Solid(0, 0, 128, 128));
        Add("white", 4, 4, AnimCompositorTests.Solid(255, 255, 255));
        Add("nopage", 4, 4);
        Add("wide", 6120, 3000, AnimCompositorTests.Solid(255, 0, 0));
        return new AnimExportScene(
            new MapSource(map),
            new HashSet<uint>(),
            hiddenLayers ?? new HashSet<uint>(),
            cube,
            h => named ? Known.GetValueOrDefault(h) : null
        );
    }

    private static AnimElement El(string symbol, string layer, float tx, float ty) =>
        AnimCompositorTests.Element(symbol, tx, ty, layer);

    private static Animation Anim(params AnimElement[] elements)
    {
        var frame = new AnimFrame();
        frame.Elements.AddRange(elements);
        var anim = new Animation { Name = "idle", FrameRate = 30 };
        anim.Frames.Add(frame);
        return anim;
    }

    // Front to back: fx, body, body, fx. The two fx layers are not adjacent, so draw order forces two groups.
    private static Animation Interleaved() =>
        Anim(El("red", "fx", -6, 0), El("blue", "body", 0, 0), El("blue", "body", 1, 3), El("red", "fx", 6, -2));

    private static (PsdDocument? Doc, string? Refusal) Build(AnimExportScene scene, Animation v, float scale = 1f) =>
        AnimPsdExport.Build(scene, v, 0, new AnimExportSize(scale, null), CancellationToken.None);

    private static ColourCube RedOnlyCube()
    {
        var px = new byte[1024 * 32 * 4];
        for (int g = 0; g < 32; g++)
        for (int b = 0; b < 32; b++)
        for (int r = 0; r < 32; r++)
        {
            int i = (g * 1024 + b * 32 + r) * 4;
            (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(r * 255 / 31), 0, 0, 255);
        }
        return ColourCube.FromKtex(KtexFile.FromLevels(KtexPixelFormat.Rgba, [new KtexLevel(1024, 32, px)]));
    }

    private static void AssertAll(byte[] pixels, byte b, byte g, byte r, byte a)
    {
        Assert.Equal(0, pixels.Length % 4);
        for (int i = 0; i < pixels.Length; i += 4)
            Assert.Equal((b, g, r, a), (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]));
    }

    private static IEnumerable<PsdLayer> Layers(IReadOnlyList<PsdWriteNode> nodes)
    {
        foreach (var node in nodes)
            switch (node)
            {
                case PsdLayer layer:
                    yield return layer;
                    break;
                case PsdGroup group:
                    foreach (var inner in Layers(group.Children))
                        yield return inner;
                    break;
            }
    }

    // Straight-alpha "over", bottom layer first; the nodes are listed top-most first.
    private static byte[] Flatten(PsdDocument doc)
    {
        int w = doc.Size.Width;
        var acc = new double[w * doc.Size.Height * 4];
        foreach (var layer in Layers(doc.Nodes).Reverse())
            for (int y = 0; y < layer.Bounds.Height; y++)
            for (int x = 0; x < layer.Bounds.Width; x++)
            {
                int s = (y * layer.Bounds.Width + x) * 4,
                    d = ((layer.Bounds.Y + y) * w + layer.Bounds.X + x) * 4;
                double a = layer.BgraStraight[s + 3] / 255.0;
                for (int c = 0; c < 3; c++)
                    acc[d + c] = layer.BgraStraight[s + c] * a + acc[d + c] * (1 - a);
                acc[d + 3] = layer.BgraStraight[s + 3] + acc[d + 3] * (1 - a);
            }
        var flat = new byte[acc.Length];
        for (int i = 0; i < acc.Length; i += 4)
        {
            if (acc[i + 3] <= 0)
                continue;
            for (int c = 0; c < 3; c++)
                flat[i + c] = (byte)Math.Clamp((int)Math.Round(acc[i + c] * 255 / acc[i + 3]), 0, 255);
            flat[i + 3] = (byte)Math.Clamp((int)Math.Round(acc[i + 3]), 0, 255);
        }
        return flat;
    }

    [Fact]
    public void Build_OneLayerPerDrawnElement_FrontMostFirst_GroupedByRunsOfTheSameAnimationLayer()
    {
        var scene = NewScene();

        var (doc, refusal) = Build(scene, Interleaved());

        Assert.Null(refusal);
        Assert.Equal(new SizeI(16, 9), doc!.Size);
        Assert.Equal(new[] { "fx", "body", "fx" }, doc.Nodes.Select(n => n.Name));
        var top = Assert.IsType<PsdGroup>(doc.Nodes[0]);
        var e0 = Assert.IsType<PsdLayer>(Assert.Single(top.Children));
        Assert.Equal(("red-0", new RectI(0, 2, 4, 4)), (e0.Name, e0.Bounds));
        AssertAll(e0.BgraStraight, 0, 0, 255, 255);
        var body = Assert.IsType<PsdGroup>(doc.Nodes[1]);
        Assert.Equal(2, body.Children.Count);
        var e1 = Assert.IsType<PsdLayer>(body.Children[0]);
        var e2 = Assert.IsType<PsdLayer>(body.Children[1]);
        Assert.Equal(("blue-0", new RectI(6, 2, 4, 4)), (e1.Name, e1.Bounds));
        Assert.Equal(("blue-0", new RectI(7, 5, 4, 4)), (e2.Name, e2.Bounds));
        AssertAll(e1.BgraStraight, 255, 0, 0, 128);
        var bottom = Assert.IsType<PsdGroup>(doc.Nodes[2]);
        var e3 = Assert.IsType<PsdLayer>(Assert.Single(bottom.Children));
        Assert.Equal(("red-0", new RectI(12, 0, 4, 4)), (e3.Name, e3.Bounds));

        var v = Interleaved();
        var plan = AnimExportBounds.Measure(scene, [v], CancellationToken.None).Plan(v, [0], new AnimExportSize(1, null)).Plan!;
        var merged = AnimExportRenderer.Frames(scene, v, [0], plan, null, CancellationToken.None).Single();
        Assert.Equal(merged.BgraStraight, doc.MergedBgraStraight);
    }

    [Fact]
    public void Build_FlatteningTheLayers_ReproducesTheMergedImageWithinTwoPerChannel()
    {
        var (doc, _) = Build(NewScene(), Interleaved());

        var flat = Flatten(doc!);

        Assert.Equal(doc!.MergedBgraStraight.Length, flat.Length);
        for (int i = 0; i < flat.Length; i++)
            Assert.True(
                Math.Abs(flat[i] - doc.MergedBgraStraight[i]) <= 2,
                $"byte {i}: layers give {flat[i]}, merged is {doc.MergedBgraStraight[i]}"
            );
        Assert.Contains(doc.MergedBgraStraight, b => b is > 0 and < 255);
    }

    [Fact]
    public void Build_WrittenAsAFile_ReadsBackWithTheSameNamesGroupsAndRectangles()
    {
        var (doc, _) = Build(NewScene(), Interleaved());
        using var file = new MemoryStream();

        PsdWriter.Write(file, doc!);

        var structure = PsdReader.ReadStructure(file.ToArray());
        var tree = PsdLayerTree.Build(structure.Layers);
        Assert.Equal(doc!.Size, structure.Size);
        // The file lists layers bottom to top.
        Assert.Equal(new[] { "fx", "body", "fx" }, tree.Select(n => n.Record.Name));
        Assert.All(tree, n => Assert.True(n.IsGroup));
        Assert.Equal(new[] { "blue-0", "blue-0" }, tree[1].Children.Select(c => c.Record.Name));
        Assert.Equal(new RectI(12, 0, 4, 4), tree[0].Children[0].Record.Bounds);
        Assert.Equal(new RectI(7, 5, 4, 4), tree[1].Children[0].Record.Bounds);
        Assert.Equal(new RectI(6, 2, 4, 4), tree[1].Children[1].Record.Bounds);
        Assert.Equal(new RectI(0, 2, 4, 4), tree[2].Children[0].Record.Bounds);
    }

    [Fact]
    public void Build_LeavesOutHiddenLayers_AndElementsThatDrawNothing()
    {
        var hidden = NewScene(hiddenLayers: new HashSet<uint> { KleiHash.Of("fx") });
        var (doc, _) = Build(hidden, Interleaved());

        Assert.Equal(new SizeI(5, 7), doc!.Size);
        var body = Assert.IsType<PsdGroup>(Assert.Single(doc.Nodes));
        Assert.Equal(
            new[] { new RectI(0, 0, 4, 4), new RectI(1, 3, 4, 4) },
            body.Children.Cast<PsdLayer>().Select(l => l.Bounds)
        );

        var (withMiss, _) = Build(NewScene(), Anim(El("red", "fx", 0, 0), El("nope", "body", 0, 0), El("red", "fx", 6, 0)));
        var single = Assert.IsType<PsdGroup>(Assert.Single(withMiss!.Nodes));
        Assert.Equal(2, single.Children.Count);
    }

    [Fact]
    public void Build_CountsTheElementsWhoseSymbolIsNotLoaded()
    {
        var anim = Anim(El("red", "fx", 0, 0), El("nope", "body", 0, 0), El("gone", "body", 3, 0), El("red", "fx", 6, 0));

        var (doc, refusal) = AnimPsdExport.Build(
            NewScene(),
            anim,
            0,
            new AnimExportSize(1, null),
            CancellationToken.None,
            out int misses
        );
        AnimPsdExport.Build(NewScene(), Interleaved(), 0, new AnimExportSize(1, null), CancellationToken.None, out int none);

        Assert.Null(refusal);
        Assert.NotNull(doc);
        Assert.Equal(2, misses);
        Assert.Equal(0, none);
    }

    [Fact]
    public void Build_AFrameThatDrawsNothing_IsRefused()
    {
        var scene = NewScene();

        foreach (var frame in new[] { Anim(), Anim(El("nope", "fx", 0, 0)), Anim(El("nopage", "fx", 0, 0)) })
        {
            var (doc, refusal) = Build(scene, frame);
            Assert.Null(doc);
            Assert.Equal(NothingToExport, refusal);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AnimPsdExport.Build(scene, Anim(El("red", "fx", 0, 0)), 5, new AnimExportSize(1, null), CancellationToken.None)
        );
    }

    [Fact]
    public void Build_ACanvasOverTheLimit_IsRefusedWithTheComputedSize()
    {
        var (doc, refusal) = Build(NewScene(), Anim(El("wide", "fx", 0, 0)));

        Assert.Null(doc);
        Assert.Equal("The export would be 6,120 × 3,000 pixels; the largest edge allowed is 4,096. Lower the scale.", refusal);
    }

    [Fact]
    public void Build_Scale_ScalesTheCanvasAndTheLayerRectangles()
    {
        var (doc, _) = Build(NewScene(), Interleaved(), scale: 2f);

        Assert.Equal(new SizeI(32, 18), doc!.Size);
        var first = Assert.IsType<PsdLayer>(Assert.Single(Assert.IsType<PsdGroup>(doc.Nodes[0]).Children));
        Assert.Equal(new RectI(0, 4, 8, 8), first.Bounds);
    }

    [Fact]
    public void Build_AnUnnamedHash_ShowsAsHex()
    {
        var (doc, _) = Build(NewScene(named: false), Anim(El("red", "fx", 0, 0)));

        var group = Assert.IsType<PsdGroup>(Assert.Single(doc!.Nodes));
        Assert.Equal($"0x{KleiHash.Of("fx"):X8}", group.Name);
        Assert.Equal($"0x{KleiHash.Of("red"):X8}-0", Assert.Single(group.Children).Name);
    }

    [Fact]
    public void Build_AppliesTheColourCubeToEachLayerAlone_AndToTheMergedImage()
    {
        var (doc, _) = Build(NewScene(cube: RedOnlyCube()), Anim(El("white", "fx", 0, 0)));

        var layer = Assert.IsType<PsdLayer>(Assert.Single(Assert.IsType<PsdGroup>(Assert.Single(doc!.Nodes)).Children));
        AssertAll(layer.BgraStraight, 0, 0, 255, 255);
        AssertAll(doc.MergedBgraStraight, 0, 0, 255, 255);
    }

    [Fact]
    public void Build_Cancelled_Throws()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            AnimPsdExport.Build(NewScene(), Interleaved(), 0, new AnimExportSize(1, null), cancelled.Token)
        );
    }

    // True when some animation layer appears in two separate runs of consecutive elements.
    private static bool Interleaves(AnimFrame frame)
    {
        var closed = new HashSet<uint>();
        uint? run = null;
        foreach (var e in frame.Elements)
        {
            if (run == e.LayerHash)
                continue;
            if (run is { } previous)
                closed.Add(previous);
            if (closed.Contains(e.LayerHash))
                return true;
            run = e.LayerHash;
        }
        return false;
    }

    [Fact]
    [Trait("Category", "Corpus")]
    public void Corpus_CountsFramesWhoseDrawOrderInterleavesAnimationLayers()
    {
        string install = DstCorpus.RequireInstall();
        string animDir = Path.Combine(install, "data", "anim");
        var snapshot = DstCorpus.Snapshot(animDir);
        int zips = 0,
            unreadable = 0,
            variants = 0,
            frames = 0,
            interleaving = 0;
        var variantsWithInterleave = new HashSet<(string, string, byte)>();
        var examples = new List<string>();
        foreach (var (path, zip, _) in DstCorpus.Zips(animDir))
        {
            if (zip?.GetEntry("anim.bin") is not { } entry)
                continue;
            zips++;
            AnimFile file;
            try
            {
                file = AnimBinary.Read(DstCorpus.ReadAll(entry));
            }
            catch (Exception)
            {
                unreadable++;
                continue;
            }
            foreach (var v in file.Animations)
            {
                variants++;
                for (int f = 0; f < v.Frames.Count; f++)
                {
                    frames++;
                    if (!Interleaves(v.Frames[f]))
                        continue;
                    interleaving++;
                    variantsWithInterleave.Add((Path.GetFileName(path), v.Name, (byte)v.Facing));
                    if (examples.Count < 10)
                        examples.Add($"{Path.GetFileName(path)} {v.Name} facing {(byte)v.Facing} frame {f}");
                }
            }
        }
        var report = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"zips={zips} unreadable={unreadable} variants={variants} frames={frames}")
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"interleaving-frames={interleaving} interleaving-variants={variantsWithInterleave.Count}"
            )
            .AppendJoin(Environment.NewLine, examples)
            .ToString();
        DstCorpus.WriteReport("anim-layer-interleave", report);
        output.WriteLine(report);

        Assert.True(zips > 0 && frames > 0, "the probe found no animation to count");
        snapshot.AssertUnchanged();
    }
}
