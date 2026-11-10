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

    [Theory]
    [InlineData(1f, -2f, -7f, 6f, 1f)]
    [InlineData(0.5f, -6f, -11f, 10f, 5f)]
    [InlineData(0.25f, -14f, -19f, 18f, 13f)]
    public void ForFrame_DividesPositionsByTheScale_AndLeavesTheUvsAlone(
        float scale,
        float left,
        float top,
        float right,
        float bottom
    )
    {
        byte[] rgba = new byte[8 * 8 * 4];
        for (int i = 3; i < rgba.Length; i += 4)
            rgba[i] = 255;

        var verts = BuildVertexBuilder.ForFrame(rgba, 8, 8, 2, -3, new PackPlacement("f", 1, 4, 0, 8, 8), 16, 16, scale);

        Assert.Equal(6, verts.Count);
        Assert.Equal(new BuildVertex(left, top, 0, 0.25f, 1f, 1f), verts[0]);
        Assert.Equal(new BuildVertex(right, top, 0, 0.75f, 1f, 1f), verts[1]);
        Assert.Equal(new BuildVertex(left, bottom, 0, 0.25f, 0.5f, 1f), verts[2]);
        Assert.Equal(new BuildVertex(right, bottom, 0, 0.75f, 0.5f, 1f), verts[4]);
    }

    [Fact]
    public void ForFrame_RejectsAScaleThatIsNotPositive()
    {
        byte[] rgba = new byte[4 * 4 * 4];
        var placement = new PackPlacement("f", 0, 0, 0, 4, 4);
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildVertexBuilder.ForFrame(rgba, 4, 4, 0, 0, placement, 8, 8, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildVertexBuilder.ForFrame(rgba, 4, 4, 0, 0, placement, 8, 8, -1f));
    }

    [Fact]
    public void ForFrame_AtHalfScale_ExtractsBackTheStoredPixels()
    {
        int w = 80,
            h = 72;
        byte[] image = BuildEditKit.Pattern(w, h, 4);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            if (x < 16 || x >= 64 || y < 16 || y >= 56)
                image.AsSpan((y * w + x) * 4, 4).Clear();
        var page = BuildEditKit.BlankPage(128, 128);
        BuildEditKit.Paste(page, 12, 8, image, w, h);
        var frame = new BuildSymbolFrame
        {
            Width = w / 0.5f,
            Height = h / 0.5f,
            X = 2,
            Y = -3,
        };
        var build = new BuildFile();

        var verts = BuildVertexBuilder.ForFrame(
            image,
            w,
            h,
            frame.X,
            frame.Y,
            new PackPlacement("f", 0, 12, 8, w, h),
            128,
            128,
            0.5f
        );
        build.Vertices.AddRange(verts);
        frame.VertexCount = (uint)verts.Count;
        BuildEditKit.NewSymbol(build, "s").Frames.Add(frame);

        Assert.True(verts.Count > 6);
        var got = BuildFrameImage.Extract(build, frame, [page], 0.5f);
        Assert.Equal((w, h), (got.Width, got.Height));
        Assert.Equal(image, got.Premultiplied);
    }
}
