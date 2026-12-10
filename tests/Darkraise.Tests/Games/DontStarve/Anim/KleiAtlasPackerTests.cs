namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Diagnostics;
using System.Text.Json;
using Darkraise.Games.DontStarve.Formats;

[Collection(AtlasTimingCollectionDefinition.Name)]
public class KleiAtlasPackerTests
{
    private static (string, int, int)[] Sizes(JsonElement c) =>
        c.GetProperty("sizes").EnumerateArray().Select(s => (s[0].GetString()!, s[1].GetInt32(), s[2].GetInt32())).ToArray();

    [Fact]
    public void Place_MatchesKleiOnEveryNonDeviatingVector()
    {
        using var doc = KleiVectors.Load("klei-atlas.json");
        int compared = 0;
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            if (c.GetProperty("deviates").GetBoolean())
                continue;
            var placements = KleiAtlasPacker.Place(
                Sizes(c),
                KleiVectors.Int(c, "maxSize"),
                c.GetProperty("square").GetBoolean(),
                out var pages
            );
            Assert.Equal(c.GetProperty("pages").EnumerateArray().Select(p => (p[0].GetInt32(), p[1].GetInt32())), pages);
            foreach (var p in placements)
            {
                var bb = c.GetProperty("bboxes").GetProperty(p.Name);
                Assert.Equal((bb[0].GetInt32(), bb[1].GetInt32(), bb[2].GetInt32()), (p.Page, p.X, p.Y));
            }
            compared++;
        }
        Assert.True(compared >= 5, $"only {compared} vectors compared");
    }

    [Fact]
    public void Pack_MipLevelsMatchKleiPixelForPixel()
    {
        using var doc = KleiVectors.Load("klei-atlas.json");
        var c = doc.RootElement.EnumerateArray().First(e => e.GetProperty("mips").ValueKind == JsonValueKind.Array);
        var srcs = c.GetProperty("srcs");
        var images = Sizes(c)
            .Select(s => new PackImage(
                s.Item1,
                s.Item2,
                s.Item3,
                Convert.FromBase64String(srcs.GetProperty(s.Item1).GetString()!)
            ))
            .ToArray();
        var page = KleiAtlasPacker.Pack(images).Pages[0];
        var mips = c.GetProperty("mips").EnumerateArray().ToArray();
        Assert.Equal(mips.Length, page.StraightLevels.Count);
        for (int i = 0; i < mips.Length; i++)
        {
            Assert.Equal(
                (mips[i][0].GetInt32(), mips[i][1].GetInt32()),
                (page.StraightLevels[i].Width, page.StraightLevels[i].Height)
            );
            Assert.Equal(Convert.FromBase64String(mips[i][2].GetString()!), page.StraightLevels[i].Rgba);
        }
    }

    [Fact]
    public void Place_InvariantsHold_IncludingASmallerSecondPage()
    {
        var rnd = new Random(7);
        // Page 0 is 256 and the 252x252 image leaves no 20-pixel gap, so the small images open a 64-pixel page 1.
        var sizes = new List<(string, int, int)> { ("big", 252, 252) };
        sizes.AddRange(Enumerable.Range(0, 6).Select(i => ($"s{i}", 20, 20)));
        sizes.AddRange(Enumerable.Range(0, 30).Select(i => ($"r{i}", rnd.Next(1, 8), rnd.Next(1, 8))));
        var placements = KleiAtlasPacker.Place(sizes, 256, false, out var pages);
        Assert.True(pages.Count >= 2 && pages[1].Width < pages[0].Width, "the input must spill onto a smaller page");
        foreach (var p in placements)
        {
            Assert.True(p.X % 4 == 0 && p.Y % 4 == 0, $"{p.Name} off the 4-pixel grid");
            Assert.True(
                p.X + p.Width <= pages[p.Page].Width && p.Y + p.Height <= pages[p.Page].Height,
                $"{p.Name} outside page {p.Page}"
            );
            Assert.DoesNotContain(
                placements,
                q =>
                    q != p
                    && q.Page == p.Page
                    && q.X < p.X + p.Width
                    && p.X < q.X + q.Width
                    && q.Y < p.Y + p.Height
                    && p.Y < q.Y + q.Height
            );
        }
        Assert.All(pages, s => Assert.True(int.IsPow2(s.Width) && int.IsPow2(s.Height) && s.Width <= 256));
    }

    [Fact]
    public void ToKtex_WritesAFullChainThatDecodes()
    {
        var packed = KleiAtlasPacker.Pack([
            new PackImage("a", 13, 9, KtexFileTests.Noise(13, 9, 5)),
            new PackImage("b", 8, 8, KtexFileTests.Noise(8, 8, 6)),
        ]);
        foreach (var page in packed.Pages)
        {
            var tex = KleiAtlasPacker.ToKtex(page);
            Assert.Equal((1, 1), (tex.Mips[^1].Width, tex.Mips[^1].Height));
            var parsed = KtexFile.Parse(tex.ToBytes());
            for (int level = 0; level < parsed.Mips.Count; level++)
                Assert.Equal(
                    parsed.Mips[level].Width * parsed.Mips[level].Height * 4,
                    parsed.Decode(level, KtexAlpha.Straight).Length
                );
        }
        Assert.Throws<ArgumentException>(() => KleiAtlasPacker.Place([("huge", 300, 10)], 256, false, out _));
    }

    [Fact]
    public void ToKtex_writes_dxt3_both_decoders_read()
    {
        var page = KleiAtlasPacker
            .Pack([
                new PackImage("a", 13, 9, KtexFileTests.Noise(13, 9, 5)),
                new PackImage("b", 16, 16, KtexFileTests.Noise(16, 16, 4)),
            ])
            .Pages[0];

        var file = KleiAtlasPacker.ToKtex(page, KtexPixelFormat.Dxt3);

        Assert.Equal(KtexPixelFormat.Dxt3, file.Format);
        Assert.Equal(page.Width * page.Height * 4, file.Decode(0, KtexAlpha.Straight).Length);
        Assert.True(KtexDecoder.TryDecode(file.ToBytes(), out var image));
        Assert.Equal((page.Width, page.Height), (image!.Width, image.Height));
    }

    [Fact]
    public void ToKtex_MipCount_KeepsTheFirstLevelsOnly_AndNeverInventsMore()
    {
        var page = KleiAtlasPacker
            .Pack([
                new PackImage("a", 24, 20, KtexFileTests.Noise(24, 20, 3)),
                new PackImage("b", 16, 16, KtexFileTests.Noise(16, 16, 4)),
            ])
            .Pages[0];
        var full = KleiAtlasPacker.ToKtex(page);

        var two = KleiAtlasPacker.ToKtex(page, KtexPixelFormat.Dxt5, 2);

        Assert.Equal(2, two.Mips.Count);
        for (int level = 0; level < 2; level++)
        {
            Assert.Equal((full.Mips[level].Width, full.Mips[level].Height), (two.Mips[level].Width, two.Mips[level].Height));
            Assert.Equal(full.Mips[level].Data, two.Mips[level].Data);
        }
        Assert.Equal(full.Mips.Count, KleiAtlasPacker.ToKtex(page, KtexPixelFormat.Dxt5, 99).Mips.Count);
        Assert.Equal(KtexPixelFormat.Dxt1, KleiAtlasPacker.ToKtex(page, KtexPixelFormat.Dxt1, 1).Format);
        Assert.Throws<ArgumentOutOfRangeException>(() => KleiAtlasPacker.ToKtex(page, KtexPixelFormat.Dxt5, 0));
    }

    [Fact]
    public void Pack_AnImageAsTallAsThePage_StillPacks()
    {
        // 100 x 128 gives a 128 px page, and the strict row test pushes it to a second page, leaving the first empty.
        var packed = KleiAtlasPacker.Pack([new PackImage("tall", 100, 128, KtexFileTests.Noise(100, 128, 9))]);
        var placed = Assert.Single(packed.Placements);
        // Klei emits the empty first page, halved; the image lands on the second page.
        Assert.Equal([(64, 64), (128, 128)], packed.Pages.Select(p => (p.Width, p.Height)));
        Assert.Equal(1, placed.Page);
        Assert.True(placed.X + placed.Width <= packed.Pages[placed.Page].Width);
        Assert.True(placed.Y + placed.Height <= packed.Pages[placed.Page].Height);
        foreach (var page in packed.Pages)
            Assert.Equal((1, 1), (KleiAtlasPacker.ToKtex(page).Mips[^1].Width, KleiAtlasPacker.ToKtex(page).Mips[^1].Height));
        Assert.Empty(KleiAtlasPacker.Place([], 2048, false, out var none));
        Assert.Empty(none);
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Place_LaysOut1200ImagesWithin300Ms()
    {
        var rnd = new Random(1200);
        var sizes = Enumerable.Range(0, 1200).Select(i => ($"n{i}", rnd.Next(16, 129), rnd.Next(16, 129))).ToList();
        KleiAtlasPacker.Place(sizes, 2048, false, out _);

        long best = long.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            var sw = Stopwatch.StartNew();
            KleiAtlasPacker.Place(sizes, 2048, false, out _);
            best = Math.Min(best, sw.ElapsedMilliseconds);
        }

        Assert.True(best < 300, $"best of three runs took {best} ms");
    }

    [Fact]
    public void Place_GivesEveryImageTheFirstFreeAlignedPositionOnTheFirstPageWithRoom()
    {
        for (int seed = 0; seed < 12; seed++)
        {
            var rnd = new Random(seed);
            int max = rnd.Next(0, 2) == 0 ? 128 : 256;
            var sizes = Enumerable
                .Range(0, rnd.Next(10, 60))
                .Select(i => ($"s{i}", rnd.Next(1, max / 2 + 1), rnd.Next(1, max / 2 + 1)))
                .ToList();
            var placements = KleiAtlasPacker.Place(sizes, max, true, out var pages);
            var byName = placements.ToDictionary(p => p.Name);
            var onPage = pages.Select(_ => new List<PackPlacement>()).ToList();

            foreach (var s in sizes.OrderByDescending(s => (long)s.Item2 * s.Item3))
            {
                var actual = byName[s.Item1];
                for (int page = 0; page <= actual.Page; page++)
                {
                    if (page == actual.Page && onPage[page].Count == 0)
                    {
                        Assert.Equal((0, 0), (actual.X, actual.Y));
                        continue;
                    }
                    var first = FirstFreeAligned(pages[page].Width, s.Item2, s.Item3, onPage[page]);
                    if (page < actual.Page)
                        Assert.True(
                            first is null,
                            $"seed {seed}: {s.Item1} fits page {page} at {first} but went to page {actual.Page}"
                        );
                    else
                        Assert.Equal<(int, int)?>(first, (actual.X, actual.Y));
                }
                onPage[actual.Page].Add(actual);
            }
        }
    }

    // Klei scans while y + h < side, so an image never touches the bottom edge of a page.
    private static (int X, int Y)? FirstFreeAligned(int side, int w, int h, List<PackPlacement> boxes)
    {
        for (int y = 0; y + h < side; y += 4)
        for (int x = 0; x + w <= side; x += 4)
            if (!boxes.Any(b => x < b.X + b.Width && x + w > b.X && y < b.Y + b.Height && y + h > b.Y))
                return (x, y);
        return null;
    }

    [Fact]
    public void BuildPage_AtFixedPlacements_EqualsEveryPageThatPackBuilds()
    {
        var rnd = new Random(7);
        var images = new List<PackImage>();
        foreach (var (name, w, h) in new[] { ("a", 24, 24), ("b", 24, 24), ("c", 8, 12), ("d", 20, 6), ("e", 24, 24) })
        {
            var rgba = new byte[w * h * 4];
            rnd.NextBytes(rgba);
            images.Add(new PackImage(name, w, h, rgba));
        }
        var byName = images.ToDictionary(i => i.Name);

        var packed = KleiAtlasPacker.Pack(images, 32, true);

        Assert.True(packed.Pages.Count > 1, "the layout must span several pages");
        for (int p = 0; p < packed.Pages.Count; p++)
        {
            var regions = packed
                .Placements.Where(x => x.Page == p)
                .Select(x => (new AtlasRect(x.X, x.Y, x.Width, x.Height), byName[x.Name].Rgba))
                .ToList();

            var built = KleiAtlasPacker.BuildPage(packed.Pages[p].Width, packed.Pages[p].Height, regions);

            Assert.Equal((packed.Pages[p].Width, packed.Pages[p].Height), (built.Width, built.Height));
            Assert.Equal(packed.Pages[p].StraightLevels.Count, built.StraightLevels.Count);
            for (int level = 0; level < built.StraightLevels.Count; level++)
            {
                Assert.Equal(
                    (packed.Pages[p].StraightLevels[level].Width, packed.Pages[p].StraightLevels[level].Height),
                    (built.StraightLevels[level].Width, built.StraightLevels[level].Height)
                );
                Assert.Equal(packed.Pages[p].StraightLevels[level].Rgba, built.StraightLevels[level].Rgba);
            }
        }
    }

    [Fact]
    public void BuildPage_PutsARegionAtItsRectInEveryMipLevel_AndDropsItOnceItsSizeReachesZero()
    {
        var rnd = new Random(11);
        var rgba = new byte[8 * 4 * 4];
        rnd.NextBytes(rgba);

        var page = KleiAtlasPacker.BuildPage(16, 8, [(new AtlasRect(4, 4, 8, 4), rgba)]);

        Assert.Equal((16, 8), (page.Width, page.Height));
        Assert.Equal(new[] { (16, 8), (8, 4), (4, 2), (2, 1), (1, 1) }, page.StraightLevels.Select(l => (l.Width, l.Height)));
        int divisor = 1;
        foreach (var level in page.StraightLevels)
        {
            var expected = new byte[level.Width * level.Height * 4];
            int bw = 8 / divisor,
                bh = 4 / divisor;
            if (bw > 0 && bh > 0)
            {
                byte[] resized = PilAntialias.Resize(rgba, 8, 4, bw, bh);
                for (int y = 0; y < bh; y++)
                    Array.Copy(resized, y * bw * 4, expected, ((4 / divisor + y) * level.Width + 4 / divisor) * 4, bw * 4);
            }
            Assert.Equal(expected, level.Rgba);
            divisor <<= 1;
        }
    }
}
