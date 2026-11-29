namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

[Trait("Category", "Corpus")]
public class BuildTextureScaleCorpusTests(ITestOutputHelper output)
{
    private sealed class Tally
    {
        public int Measured,
            ScaleOne,
            Scaled,
            NoPages,
            Unreadable;
        public float Lowest = 1f;
        public readonly StringBuilder Refusals = new();
        public int RefusalCount;
    }

    private static void Visit(string where, ZipArchive zip, Tally t)
    {
        if (zip.GetEntry("build.bin") is not { } entry)
            return;
        BuildFile build;
        try
        {
            build = BuildBinary.Read(DstCorpus.ReadAll(entry));
        }
        catch (DstFormatException)
        {
            t.Unreadable++;
            return;
        }
        var sizes = new List<(int Width, int Height)?>();
        foreach (string name in build.AtlasNames)
        {
            (int, int)? size = null;
            if (zip.GetEntry(name) is { } page)
                try
                {
                    var mip = KtexFile.Parse(DstCorpus.ReadAll(page)).Mips[0];
                    size = (mip.Width, mip.Height);
                }
                catch (DstFormatException) { }
            sizes.Add(size);
        }
        if (build.AtlasNames.Count == 0 || sizes.Any(s => s is null))
        {
            t.NoPages++;
            return;
        }
        var result = BuildTextureScale.Measure(build, sizes);
        if (result.Reason is not null)
        {
            t.RefusalCount++;
            t.Refusals.AppendLine(CultureInfo.InvariantCulture, $"{where}: {result.Reason}");
            return;
        }
        t.Measured++;
        if (result.Scale == 1f)
            t.ScaleOne++;
        else
        {
            t.Scaled++;
            t.Lowest = Math.Min(t.Lowest, result.Scale);
        }
    }

    private void Verdict(string name, Tally t, int scaleOneFloor, int scaledFloor, bool refusalsAllowed)
    {
        string head = string.Create(
            CultureInfo.InvariantCulture,
            $"{name}: measured {t.Measured}, scale 1 {t.ScaleOne} (floor {scaleOneFloor}), scaled {t.Scaled} (floor {scaledFloor}), lowest {t.Lowest:0.000}, refused {t.RefusalCount}, no pages {t.NoPages}, unreadable {t.Unreadable}"
        );
        DstCorpus.WriteReport("build-scale-" + name, head + Environment.NewLine + t.Refusals);
        output.WriteLine(head);
        output.WriteLine(t.Refusals.ToString());
        // Mod tools can pack frames at genuinely different scales (3467205041's dusk_fxs.zip spans 0.03 to 13 page
        // pixels per unit), which the editor refuses by design; the floors still catch a wave of false refusals.
        Assert.True(refusalsAllowed || t.RefusalCount == 0, head + Environment.NewLine + t.Refusals);
        Assert.True(t.ScaleOne >= scaleOneFloor && t.Scaled >= scaledFloor, head);
    }

    [Fact]
    public void Vanilla_EveryBuildWithItsPagesHasOneScale()
    {
        string install = DstCorpus.RequireInstall();
        var snap = DstCorpus.Snapshot(Path.Combine(install, "data", "anim"));
        var t = new Tally();
        foreach (var (path, zip, _) in DstCorpus.Zips(Path.Combine(install, "data", "anim")))
            if (zip is not null)
                Visit(path, zip, t);
        Verdict("vanilla", t, 2223, 832, refusalsAllowed: false);
        snap.AssertUnchanged();
    }

    [Fact]
    public void Mods_EveryBuildWithItsPagesHasOneScale()
    {
        string install = DstCorpus.RequireInstall();
        string mods = Path.Combine(install, "mods");
        string? workshop = DstCorpus.Workshop(install);
        var snap = DstCorpus.Snapshot(mods, workshop);
        var t = new Tally();
        foreach (var (path, zip, _) in DstCorpus.Zips(mods, workshop))
            if (zip is not null)
                Visit(path, zip, t);
        Verdict("mods", t, 973, 40, refusalsAllowed: true);
        snap.AssertUnchanged();
    }

    [Fact]
    public void CrabKing_EveryFrameExtractsToItsStoredSize()
    {
        string install = DstCorpus.RequireInstall();
        string path = Path.Combine(install, "data", "anim", "crab_king_build.zip");
        Assert.True(File.Exists(path), $"{path} does not exist");
        var snap = DstCorpus.Snapshot(Path.Combine(install, "data", "anim"));
        using (var zip = ZipFile.OpenRead(path))
        {
            var build = BuildBinary.Read(DstCorpus.ReadAll(zip.GetEntry("build.bin")!));
            var ktex = build.AtlasNames.Select(n => KtexFile.Parse(DstCorpus.ReadAll(zip.GetEntry(n)!))).ToList();
            var sizes = ktex.Select(k => ((int Width, int Height)?)(k.Mips[0].Width, k.Mips[0].Height)).ToList();
            var scale = BuildTextureScale.Measure(build, sizes);
            Assert.Null(scale.Reason);
            var pages = ktex.Select(BuildPagePixels.FromKtex).ToList();
            int frames = 0;
            foreach (var frame in build.Symbols.SelectMany(s => s.Frames))
            {
                var got = BuildFrameImage.Extract(build, frame, pages, scale.Scale);
                Assert.Equal((int)Math.Round((double)frame.Width * scale.Scale, MidpointRounding.AwayFromZero), got.Width);
                Assert.Equal((int)Math.Round((double)frame.Height * scale.Scale, MidpointRounding.AwayFromZero), got.Height);
                if (frame.VertexCount > 0)
                    Assert.Contains(
                        Enumerable.Range(0, got.Width * got.Height).Select(i => got.Premultiplied[i * 4 + 3]),
                        a => a > 0
                    );
                frames++;
            }
            Assert.Equal(384, frames);
        }
        snap.AssertUnchanged();
    }
}
