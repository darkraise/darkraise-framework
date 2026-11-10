namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

public class BuildRepackTests
{
    private static List<FramePixels> ExtractAll(BuildFile build, IReadOnlyList<BuildPagePixels?> pages, float scale) =>
        build.Symbols.SelectMany(s => s.Frames).Select(f => BuildFrameImage.Extract(build, f, pages, scale)).ToList();

    private static List<BuildPagePixels?> Decode(IEnumerable<KtexFile> files) =>
        files.Select(f => (BuildPagePixels?)BuildPagePixels.FromKtex(f)).ToList();

    private static FramePixels Flat(int w, int h, byte r, byte g, byte b)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = r;
            px[i + 1] = g;
            px[i + 2] = b;
            px[i + 3] = 255;
        }
        return new FramePixels(w, h, px);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0.5f)]
    public void Repack_MergesPages_KeepsEveryFramesPixelsPlaceAndMetadata(float scale)
    {
        var src = RepackFixture.Make(scale);
        var before = ExtractAll(src.Build, src.Pages, scale);

        var result = BuildEditing.Repack(src.Build, src.Pages, scale, 128, KtexPixelFormat.Dxt5, 1);

        Assert.Single(result.Pages);
        Assert.Equal(new[] { "atlas-0.tex" }, result.PageNames);
        Assert.Equal(result.PageNames, result.Build.AtlasNames);
        var after = ExtractAll(result.Build, Decode(result.Pages), scale);
        Assert.Equal(before.Count, after.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Equal((before[i].Width, before[i].Height), (after[i].Width, after[i].Height));
            Assert.True(RepackFixture.MaxDiff(before[i].Premultiplied, after[i].Premultiplied) <= 8, $"frame {i} pixels drifted");
        }
        Assert.Equal(src.Build.Symbols.Select(s => s.NameHash), result.Build.Symbols.Select(s => s.NameHash));
        Assert.Equal(src.Build.Names.Entries, result.Build.Names.Entries);
        var sizes = result.Pages.Select(p => (p.Mips[0].Width, p.Mips[0].Height)).ToList();
        int moved = 0;
        for (int s = 0; s < src.Build.Symbols.Count; s++)
        for (int f = 0; f < src.Build.Symbols[s].Frames.Count; f++)
        {
            var old = src.Build.Symbols[s].Frames[f];
            var now = result.Build.Symbols[s].Frames[f];
            Assert.Equal(
                (old.FrameNumber, old.Duration, old.X, old.Y, old.Width, old.Height),
                (now.FrameNumber, now.Duration, now.X, now.Y, now.Width, now.Height)
            );
            Assert.Equal(RepackFixture.Positions(src.Build, old), RepackFixture.Positions(result.Build, now));
            if (RepackFixture.UvRect(src.Build, old, RepackFixture.PageSizes) != RepackFixture.UvRect(result.Build, now, sizes))
                moved++;
        }
        Assert.True(moved > 0, "a repack must lay the frames out again");
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0.5f)]
    public void RepackPages_HoldEveryFramesStraightPixelsAtItsNewPlace_ByteForByte(float scale)
    {
        var src = RepackFixture.Make(scale);
        var before = ExtractAll(src.Build, src.Pages, scale);

        var pages = BuildEditing.RepackPages(src.Build, src.Pages, scale, 128, null, out var repacked);

        var sizes = pages.Select(p => (p.Width, p.Height)).ToList();
        int i = 0;
        foreach (var frame in repacked.Symbols.SelectMany(s => s.Frames))
        {
            var rect = RepackFixture.UvRect(repacked, frame, sizes);
            Assert.Equal((before[i].Width, before[i].Height), (rect.W, rect.H));
            byte[] expected = BuildAlpha.ToStraight(before[i].Premultiplied);
            byte[] level0 = pages[rect.Page].StraightLevels[0].Rgba;
            int stride = pages[rect.Page].Width * 4;
            for (int y = 0; y < rect.H; y++)
                Assert.True(
                    level0
                        .AsSpan((rect.Y + y) * stride + rect.X * 4, rect.W * 4)
                        .SequenceEqual(expected.AsSpan(y * rect.W * 4, rect.W * 4)),
                    $"frame {i} row {y}"
                );
            i++;
        }
    }

    [Fact]
    public void RepackPages_RefusesFramesHoldingMorePixelsTogetherThanTheLimit()
    {
        var src = RepackFixture.Make(1f);
        long total = ExtractAll(src.Build, src.Pages, 1f).Sum(f => (long)f.Width * f.Height);

        BuildEditing.RepackPages(src.Build, src.Pages, 1f, 128, null, out _, maxTotalPixels: total);
        Assert.Throws<InvalidDataException>(() =>
            BuildEditing.RepackPages(src.Build, src.Pages, 1f, 128, null, out _, maxTotalPixels: total - 1)
        );
        Assert.Throws<InvalidDataException>(() =>
            BuildEditing.RepackPages(
                src.Build,
                src.Pages,
                1f,
                128,
                [new RepackAddition(0, null, Flat(1, 1, 9, 9, 9))],
                out _,
                maxTotalPixels: total
            )
        );
    }

    [Fact]
    public void Repack_WithASmallMaxSize_SpillsToMorePages_NamedInOrder()
    {
        var src = RepackFixture.Make(1f);

        var result = BuildEditing.Repack(src.Build, src.Pages, 1f, 64, KtexPixelFormat.Dxt5, 1);

        Assert.True(result.Pages.Count >= 2);
        Assert.Equal(Enumerable.Range(0, result.Pages.Count).Select(n => $"atlas-{n}.tex"), result.PageNames);
        var sizes = result.Pages.Select(p => (p.Mips[0].Width, p.Mips[0].Height)).ToList();
        Assert.All(
            result.Build.Symbols.SelectMany(s => s.Frames),
            f => Assert.InRange(RepackFixture.UvRect(result.Build, f, sizes).Page, 0, result.Pages.Count - 1)
        );
    }

    [Fact]
    public void Repack_EncodesWithTheGivenFormatAndMipCount()
    {
        var src = RepackFixture.Make(1f);

        var result = BuildEditing.Repack(src.Build, src.Pages, 1f, 128, KtexPixelFormat.Dxt1, 3);

        Assert.All(
            result.Pages,
            p =>
            {
                Assert.Equal(KtexPixelFormat.Dxt1, p.Format);
                Assert.Equal(3, p.Mips.Count);
            }
        );
    }

    [Fact]
    public void Repack_LeavesItsInputsUntouched_AndReturnsAnAlreadyCompactTable()
    {
        var src = RepackFixture.Make(1f);
        byte[] buildBefore = BuildBinary.Write(src.Build);
        var pagesBefore = src.Pages.Select(p => (byte[])p!.Premultiplied.Clone()).ToList();

        var result = BuildEditing.Repack(src.Build, src.Pages, 1f, 128, KtexPixelFormat.Dxt5, 1);

        Assert.Equal(buildBefore, BuildBinary.Write(src.Build));
        for (int i = 0; i < pagesBefore.Count; i++)
            Assert.Equal(pagesBefore[i], src.Pages[i]!.Premultiplied);
        Assert.Equal(BuildBinary.Write(result.Build), BuildBinary.Write(BuildEditing.Compact(result.Build)));
    }

    [Fact]
    public void Repack_NamesTheFrameThatExceedsMaxSize()
    {
        var src = RepackFixture.Make(1f);

        var ex = Assert.Throws<ArgumentException>(() =>
            BuildEditing.Repack(src.Build, src.Pages, 1f, 39, KtexPixelFormat.Dxt5, 1)
        );

        Assert.Contains("head", ex.Message);
        Assert.Contains("frame 1", ex.Message);
    }

    [Fact]
    public void Repack_DoesNotPackAFrameWithNoVisiblePixels()
    {
        var src = RepackFixture.Make(1f);
        var blank = new BuildSymbol { NameHash = src.Build.Names.Add("blank") };
        blank.Frames.Add(
            new BuildSymbolFrame
            {
                FrameNumber = 0,
                Duration = 1,
                Width = 10,
                Height = 10,
                VertexStart = 0,
                VertexCount = 0,
            }
        );
        src.Build.Symbols.Add(blank);

        var result = BuildEditing.Repack(src.Build, src.Pages, 1f, 128, KtexPixelFormat.Dxt5, 1);

        var frame = result.Build.Symbols[^1].Frames[0];
        Assert.Equal(0u, frame.VertexCount);
        Assert.Equal((10f, 10f), (frame.Width, frame.Height));
        Assert.Equal(BuildBinary.Write(result.Build), BuildBinary.Write(BuildEditing.Compact(result.Build)));
    }

    [Fact]
    public void Repack_RefusesWhenAPageAFrameReadsIsMissing()
    {
        var src = RepackFixture.Make(1f);
        var pages = new List<BuildPagePixels?>(src.Pages) { [0] = null };

        var ex = Assert.Throws<InvalidOperationException>(() =>
            BuildEditing.Repack(src.Build, pages, 1f, 128, KtexPixelFormat.Dxt5, 1)
        );

        Assert.Contains("atlas-0.tex", ex.Message);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0.5f)]
    public void Repack_WithAdditions_ReplacesOneFrameAndAppendsAnother(float scale)
    {
        var src = RepackFixture.Make(scale);
        var before = ExtractAll(src.Build, src.Pages, scale);
        var replacement = Flat(60, 50, 200, 10, 10);
        var appended = Flat(30, 30, 10, 10, 200);
        // symbols are arm (0), head (1), leg (2)
        var additions = new[] { new RepackAddition(0, 0, replacement), new RepackAddition(1, null, appended) };

        var result = BuildEditing.Repack(src.Build, src.Pages, scale, 128, KtexPixelFormat.Dxt5, 1, additions);

        var armFrame = result.Build.Symbols[0].Frames[0];
        var oldArm = src.Build.Symbols[0].Frames[0];
        Assert.Equal(
            (oldArm.FrameNumber, oldArm.Duration, oldArm.X, oldArm.Y),
            (armFrame.FrameNumber, armFrame.Duration, armFrame.X, armFrame.Y)
        );
        Assert.Equal((60 / scale, 50 / scale), (armFrame.Width, armFrame.Height));
        var head = result.Build.Symbols[1].Frames;
        Assert.Equal(3, head.Count);
        var added = head[2];
        Assert.Equal((2u, 1u, 0f, 0f), (added.FrameNumber, added.Duration, added.X, added.Y));
        Assert.Equal((30 / scale, 30 / scale), (added.Width, added.Height));
        var quad = RepackFixture.Positions(result.Build, added);
        Assert.Equal((-added.Width / 2, added.Width / 2), (quad.Min(p => p.X), quad.Max(p => p.X)));
        Assert.Equal((-added.Height / 2, added.Height / 2), (quad.Min(p => p.Y), quad.Max(p => p.Y)));

        var pages = Decode(result.Pages);
        Assert.True(
            RepackFixture.MaxDiff(
                replacement.Premultiplied,
                BuildFrameImage.Extract(result.Build, armFrame, pages, scale).Premultiplied
            ) <= 8
        );
        Assert.True(
            RepackFixture.MaxDiff(
                appended.Premultiplied,
                BuildFrameImage.Extract(result.Build, added, pages, scale).Premultiplied
            ) <= 8
        );
        // every other frame keeps its pixels: before[] index 1 is arm frame 1
        var arm1 = BuildFrameImage.Extract(result.Build, result.Build.Symbols[0].Frames[1], pages, scale);
        Assert.True(RepackFixture.MaxDiff(before[1].Premultiplied, arm1.Premultiplied) <= 8);
    }

    [Fact]
    public void Repack_RefusesAdditionsThatNameNothingOrNameAFrameTwice()
    {
        var src = RepackFixture.Make(1f);
        var image = Flat(8, 8, 1, 2, 3);

        Assert.Throws<ArgumentException>(() =>
            BuildEditing.Repack(src.Build, src.Pages, 1f, 128, KtexPixelFormat.Dxt5, 1, [new RepackAddition(9, null, image)])
        );
        Assert.Throws<ArgumentException>(() =>
            BuildEditing.Repack(src.Build, src.Pages, 1f, 128, KtexPixelFormat.Dxt5, 1, [new RepackAddition(0, 5, image)])
        );
        Assert.Throws<ArgumentException>(() =>
            BuildEditing.Repack(
                src.Build,
                src.Pages,
                1f,
                128,
                KtexPixelFormat.Dxt5,
                1,
                [new RepackAddition(0, 0, image), new RepackAddition(0, 0, image)]
            )
        );
    }

    [Fact]
    public void Repack_NamesAnAppendedFrameThatExceedsMaxSize()
    {
        var src = RepackFixture.Make(1f);

        var ex = Assert.Throws<ArgumentException>(() =>
            BuildEditing.Repack(
                src.Build,
                src.Pages,
                1f,
                64,
                KtexPixelFormat.Dxt5,
                1,
                [new RepackAddition(1, null, Flat(100, 10, 1, 2, 3))]
            )
        );

        Assert.Contains("head", ex.Message);
        Assert.Contains("frame 2", ex.Message);
    }
}
