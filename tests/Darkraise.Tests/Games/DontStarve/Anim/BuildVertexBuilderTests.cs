namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

public class BuildVertexBuilderTests
{
    [Fact]
    public void Regions_MatchKleiQuadtreeOnEveryVector()
    {
        using var doc = KleiVectors.Load("klei-regions.json");
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            var (alpha, opaque) = BuildVertexBuilder.Regions(
                KleiVectors.Bytes(c, "src"),
                KleiVectors.Int(c, "w"),
                KleiVectors.Int(c, "h")
            );
            Assert.Equal(
                c.GetProperty("alpha")
                    .EnumerateArray()
                    .Select(r => new ImageRegion(r[0].GetInt32(), r[1].GetInt32(), r[2].GetInt32(), r[3].GetInt32())),
                alpha
            );
            Assert.Equal(
                c.GetProperty("opaque")
                    .EnumerateArray()
                    .Select(r => new ImageRegion(r[0].GetInt32(), r[1].GetInt32(), r[2].GetInt32(), r[3].GetInt32())),
                opaque
            );
        }
    }

    [Fact]
    public void ForFrame_SixVerticesPerRegion_CoveringEveryVisiblePixel()
    {
        int w = 70,
            h = 45;
        byte[] rgba = new byte[w * h * 4];
        for (int y = 5; y < 40; y++)
        for (int x = 3; x < 66; x++)
            rgba[(y * w + x) * 4 + 3] = (byte)(x < 30 ? 255 : 100);
        var placement = new PackPlacement("f", 1, 8, 12, w, h);
        var verts = BuildVertexBuilder.ForFrame(rgba, w, h, 10, 20, placement, 128, 64);
        var (alpha, opaque) = BuildVertexBuilder.Regions(rgba, w, h);
        Assert.Equal((alpha.Count + opaque.Count) * 6, verts.Count);
        Assert.All(verts, v => Assert.True(v.U is >= 0 and <= 1 && v.V is >= 0 and <= 1 && v.W == 1 && v.Z == 0));
        var regions = alpha.Concat(opaque).ToList();
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            if (rgba[(y * w + x) * 4 + 3] > 0)
                Assert.Contains(regions, r => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height);
        Assert.DoesNotContain(
            regions,
            r => Enumerable.Range(r.Y, r.Height).All(y => Enumerable.Range(r.X, r.Width).All(x => rgba[(y * w + x) * 4 + 3] == 0))
        );
    }

    [Fact]
    public void Compose_SortsSymbolsByHashAndFramesByNumber_AndRoundTrips()
    {
        var images = new Dictionary<string, PackImage>
        {
            ["a0"] = new("a0", 8, 8, KtexFileTests.Noise(8, 8, 8)),
            ["a1"] = new("a1", 8, 8, KtexFileTests.Noise(8, 8, 9)),
            ["b0"] = new("b0", 16, 4, KtexFileTests.Noise(16, 4, 10)),
        };
        var packed = KleiAtlasPacker.Pack([.. images.Values]);
        ComposeSymbol[] symbols =
        [
            new("zeta", [new ComposeFrame(1, 1, 0, 0, "a1"), new ComposeFrame(0, 1, 0, 0, "a0")]),
            new("alpha", [new ComposeFrame(0, 3, 2, -2, "b0")]),
        ];
        var build = BuildFile.Compose("test", symbols, images, packed, ["atlas-0.tex"]);
        Assert.True(build.Symbols.Select(s => s.NameHash).SequenceEqual(build.Symbols.Select(s => s.NameHash).Order()));
        Assert.All(
            build.Symbols,
            s => Assert.True(s.Frames.Select(f => f.FrameNumber).SequenceEqual(s.Frames.Select(f => f.FrameNumber).Order()))
        );
        byte[] bytes = BuildBinary.Write(build);
        Assert.Equal(bytes, BuildBinary.Write(BuildBinary.Read(bytes)));
        Assert.Equal(2, BuildBinary.Read(bytes).Names.Entries.Count);
    }
}
