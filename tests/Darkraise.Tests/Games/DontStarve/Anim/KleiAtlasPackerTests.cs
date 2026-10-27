namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Text.Json;
using Darkraise.Games.DontStarve.Formats;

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
                Assert.Equal(parsed.Mips[level].Width * parsed.Mips[level].Height * 4, parsed.Decode(level, KtexAlpha.Straight).Length);
        }
        Assert.Throws<ArgumentException>(() => KleiAtlasPacker.Place([("huge", 300, 10)], 256, false, out _));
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
}
