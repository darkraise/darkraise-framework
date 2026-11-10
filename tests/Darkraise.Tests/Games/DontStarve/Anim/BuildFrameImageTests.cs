namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

public class BuildFrameImageTests
{
    private static byte[] Premultiplied(byte[] straight)
    {
        var copy = (byte[])straight.Clone();
        KtexPixels.Premultiply(copy);
        return copy;
    }

    // Transparent border, left half opaque, right half 100/255 alpha, so the quadtree yields alpha and opaque quads.
    private static byte[] Sprite(int w, int h, int seed)
    {
        byte[] px = BuildEditKit.Pattern(w, h, seed);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            px[(y * w + x) * 4 + 3] = (byte)(
                x < 3 || x >= w - 4 || y < 5 || y >= h - 5 ? 0
                : x < w / 2 ? 255
                : 100
            );
        return px;
    }

    private static (BuildFile Build, List<BuildPagePixels> Pages, Dictionary<string, PackImage> Images) Composed()
    {
        var images = new Dictionary<string, PackImage>
        {
            ["a"] = new("a", 70, 46, Sprite(70, 46, 1)),
            ["b"] = new("b", 40, 30, Sprite(40, 30, 2)),
        };
        var packed = KleiAtlasPacker.Pack([.. images.Values]);
        ComposeSymbol[] symbols =
        [
            new("wide", [new ComposeFrame(0, 1, 2, -2, "a")]),
            new("small", [new ComposeFrame(0, 1, 0, 0, "b"), new ComposeFrame(1, 1, 4, 6, "b")]),
        ];
        var build = BuildFile.Compose("t", symbols, images, packed, ["atlas-0.tex"]);
        var pages = packed.Pages.Select(p => BuildEditKit.BlankPage(p.Width, p.Height)).ToList();
        foreach (var placement in packed.Placements)
            BuildEditKit.Paste(
                pages[placement.Page],
                placement.X,
                placement.Y,
                Premultiplied(images[placement.Name].Rgba),
                placement.Width,
                placement.Height
            );
        return (build, pages, images);
    }

    [Fact]
    public void PagePixels_RejectsAWrongLength_AndCloneDoesNotShareTheArray()
    {
        Assert.Throws<ArgumentException>(() => new BuildPagePixels(2, 2, new byte[15]));
        var page = new BuildPagePixels(2, 1, [1, 2, 3, 4, 5, 6, 7, 8]);
        var clone = page.Clone();
        clone.Premultiplied[0] = 99;
        Assert.Equal((byte)1, page.Premultiplied[0]);
        Assert.Equal((2, 1), (clone.Width, clone.Height));
    }

    [Fact]
    public void PagePixels_FromKtex_IsLevelZeroPremultipliedTopDown()
    {
        byte[] px = [200, 100, 50, 255, 60, 30, 10, 128, 0, 0, 0, 0, 255, 255, 255, 255];
        var page = BuildPagePixels.FromKtex(KtexFile.FromLevels(KtexPixelFormat.Rgba, [new KtexLevel(2, 2, px)]));
        Assert.Equal((2, 2), (page.Width, page.Height));
        Assert.Equal(px, page.Premultiplied);
    }

    [Fact]
    public void Extract_ScaleOne_EqualsTheComposedImage_AndTheCompositorDrawsTheSamePixels()
    {
        var (build, pages, images) = Composed();
        foreach (var (symbolName, number, imageName) in new[] { ("wide", 0u, "a"), ("small", 0u, "b"), ("small", 1u, "b") })
        {
            var symbol = build.Symbols.Single(s => s.NameHash == KleiHash.Of(symbolName));
            var frame = symbol.Frames.Single(f => f.FrameNumber == number);
            var image = images[imageName];

            var got = BuildFrameImage.Extract(build, frame, pages, 1f);

            Assert.Equal((image.Width, image.Height), (got.Width, got.Height));
            Assert.Equal(Premultiplied(image.Rgba), got.Premultiplied);

            var render = BuildEditKit.RenderFrame(build, pages, symbolName, number);
            int left = (int)(frame.X - frame.Width / 2),
                top = (int)(frame.Y - frame.Height / 2),
                covered = 0;
            for (int ry = 0; ry < render.Height; ry++)
            for (int rx = 0; rx < render.Width; rx++)
            {
                int o = (ry * render.Width + rx) * 4;
                if (render.Bgra[o + 3] == 0)
                    continue;
                int ix = rx - render.OriginX - left,
                    iy = ry - render.OriginY - top;
                Assert.True(
                    ix >= 0 && ix < got.Width && iy >= 0 && iy < got.Height,
                    $"{symbolName} {number}: render pixel {rx},{ry} is outside the image"
                );
                int s = (iy * got.Width + ix) * 4;
                Assert.InRange(Math.Abs(render.Bgra[o + 2] - got.Premultiplied[s]), 0, 1);
                Assert.InRange(Math.Abs(render.Bgra[o + 1] - got.Premultiplied[s + 1]), 0, 1);
                Assert.InRange(Math.Abs(render.Bgra[o] - got.Premultiplied[s + 2]), 0, 1);
                Assert.InRange(Math.Abs(render.Bgra[o + 3] - got.Premultiplied[s + 3]), 0, 1);
                covered++;
            }
            Assert.True(covered > 500, $"{symbolName} {number}: the compositor drew only {covered} pixels");
        }
    }

    [Fact]
    public void Extract_AtHalfScale_CopiesEachQuadToItsPlace_AndLeavesGapsTransparent()
    {
        var build = new BuildFile { Name = "half" };
        List<BuildPagePixels> pages = [BuildEditKit.BlankPage(64, 32)];
        byte[] pattern = BuildEditKit.Pattern(20, 10, 5);
        BuildEditKit.Paste(pages[0], 8, 4, pattern, 20, 10);
        var symbol = BuildEditKit.NewSymbol(build, "s");
        var frame = BuildEditKit.AddFrame(
            build,
            symbol,
            0,
            1,
            0,
            0,
            40,
            20,
            0.5f,
            new KitQuad(0, 64, 32, 8, 4, 10, 10),
            new KitQuad(0, 64, 32, 22, 4, 6, 10, OffsetX: 28)
        );

        var got = BuildFrameImage.Extract(build, frame, pages, 0.5f);

        Assert.Equal((20, 10), (got.Width, got.Height));
        byte[] expected = (byte[])pattern.Clone();
        for (int y = 0; y < 10; y++)
        for (int x = 10; x < 14; x++)
            expected.AsSpan((y * 20 + x) * 4, 4).Clear();
        Assert.Equal(expected, got.Premultiplied);
    }

    [Fact]
    public void Extract_RoundsHalfSizesAwayFromZero()
    {
        var build = new BuildFile { Name = "odd" };
        List<BuildPagePixels> pages = [BuildEditKit.BlankPage(32, 16)];
        byte[] pattern = BuildEditKit.Pattern(17, 11, 6);
        BuildEditKit.Paste(pages[0], 2, 2, pattern, 17, 11);
        var symbol = BuildEditKit.NewSymbol(build, "s");
        var frame = BuildEditKit.AddFrame(build, symbol, 0, 1, 0, 0, 33, 21, 0.5f, new KitQuad(0, 32, 16, 2, 2, 17, 11));

        var got = BuildFrameImage.Extract(build, frame, pages, 0.5f);

        Assert.Equal((17, 11), (got.Width, got.Height));
        Assert.Equal(pattern, got.Premultiplied);
    }

    [Theory]
    [InlineData(5000f, 5000f)]
    [InlineData(20000000f, 0f)]
    [InlineData(float.NaN, 8f)]
    [InlineData(float.PositiveInfinity, 8f)]
    public void Extract_RefusesAFrameSizeOverTheLimitOrNotANumber_BeforeAllocating(float width, float height)
    {
        var build = new BuildFile { Name = "huge" };
        var symbol = BuildEditKit.NewSymbol(build, "s");
        var frame = new BuildSymbolFrame
        {
            FrameNumber = 3,
            Duration = 1,
            Width = width,
            Height = height,
        };
        symbol.Frames.Add(frame);

        var ex = Assert.Throws<InvalidDataException>(() => BuildFrameImage.Extract(build, frame, [], 1f));

        Assert.StartsWith("Frame 3 is ", ex.Message);
    }

    [Fact]
    public void Extract_KeepsAFrameAtTheLimit_AndAnEmptyFrame()
    {
        var build = new BuildFile { Name = "edge" };
        var symbol = BuildEditKit.NewSymbol(build, "s");
        var empty = new BuildSymbolFrame { Duration = 1 };
        var edge = new BuildSymbolFrame
        {
            Duration = 1,
            Width = 8192,
            Height = 8192,
        };
        symbol.Frames.Add(empty);
        symbol.Frames.Add(edge);

        var none = BuildFrameImage.Extract(build, empty, [], 1f);
        var largest = BuildFrameImage.Extract(build, edge, [], 0.5f);

        Assert.Equal((0, 0, 0), (none.Width, none.Height, none.Premultiplied.Length));
        Assert.Equal((4096, 4096), (largest.Width, largest.Height));
    }

    [Fact]
    public void Extract_NamesTheMissingPage()
    {
        var build = new BuildFile { Name = "missing" };
        var symbol = BuildEditKit.NewSymbol(build, "s");
        var frame = BuildEditKit.AddFrame(build, symbol, 0, 1, 0, 0, 8, 8, 1f, new KitQuad(0, 16, 16, 0, 0, 8, 8));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            BuildFrameImage.Extract(build, frame, new BuildPagePixels?[] { null }, 1f)
        );

        Assert.Contains("page 0", ex.Message);
    }
}
