namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Formats;

[Trait("Category", "Corpus")]
public class DstAnimCorpusIndexTests(ITestOutputHelper output)
{
    [Fact]
    public void Vanilla_IndexAnswersBanksBuildsSkinsAndNames()
    {
        string install = DstCorpus.RequireInstall();
        string data = Path.Combine(install, "data");
        var snap = DstCorpus.Snapshot(data);
        var clock = Stopwatch.StartNew();
        var index = AnimCorpusIndex.Scan([], data, null, default);
        long scanMs = clock.ElapsedMilliseconds;
        var banks = index
            .ZipsForBank(KleiHash.Of("wilson"))
            .Select(s => Path.GetFileName(s.Path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("player_basic.zip", banks);
        Assert.Contains("player_actions.zip", banks);
        Assert.Contains(
            index.ZipsForBuild("wilson"),
            s => Path.GetFileName(s.Path).Equals("wilson.zip", StringComparison.OrdinalIgnoreCase)
        );
        var bundleEntries = index.Sources.Where(s => s.InnerEntry is not null).ToList();
        Assert.True(bundleEntries.Count >= 3430, $"{bundleEntries.Count} bundle builds");
        Assert.All(bundleEntries, s => Assert.NotNull(index.DynFor(s)));
        Assert.Equal("wilson", index.NameOf(KleiHash.Of("wilson")), ignoreCase: true);

        string snapshot = Path.Combine(DstCorpus.TempDir("index"), "index.bin");
        using (var fs = File.Create(snapshot))
            index.Write(fs);
        clock.Restart();
        AnimCorpusIndex? read;
        using (var fs = File.OpenRead(snapshot))
            read = AnimCorpusIndex.Read(fs);
        long readMs = clock.ElapsedMilliseconds;
        Assert.NotNull(read);
        Assert.Equal(index.ZipsForBuild("wilson"), read.ZipsForBuild("wilson"));
        string timing =
            $"cold scan {scanMs} ms (target 30000), snapshot read {readMs} ms (target 1000), failures {index.Failures.Count}";
        output.WriteLine(timing);
        DstCorpus.WriteReport(
            "index",
            timing
                + Environment.NewLine
                + string.Join(
                    Environment.NewLine,
                    index.Failures.Select(f => $"{f.Source.Path}!{f.Source.InnerEntry}: {f.Error}")
                )
        );
        Assert.All(index.Failures, f => Assert.Matches("^(DstFormatException|InvalidDataException|IOException):", f.Error));
        Assert.True(scanMs <= 60000 && readMs <= 2000, timing);
        snap.AssertUnchanged();
    }

    [Fact]
    public void Update_AfterTouchingOneCopiedZip_RescansOnlyIt()
    {
        string install = DstCorpus.RequireInstall();
        string temp = DstCorpus.TempDir("index-update");
        File.Copy(Path.Combine(install, "data", "anim", "wilson.zip"), Path.Combine(temp, "wilson.zip"));
        var index = AnimCorpusIndex.Scan([temp], Path.Combine(install, "data"), null, default);
        File.SetLastWriteTimeUtc(Path.Combine(temp, "wilson.zip"), DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(1, index.Update([temp], Path.Combine(install, "data"), default).Rescanned);
    }

    [Fact]
    public void HashlessBuilds_GetSymbolNamesFromTheCorpus()
    {
        string install = DstCorpus.RequireInstall();
        var index = AnimCorpusIndex.Scan(
            [Path.Combine(install, "mods"), DstCorpus.Workshop(install) ?? ""],
            Path.Combine(install, "data"),
            null,
            default
        );
        int symbols = 0,
            named = 0;
        foreach (var (path, zip, _) in DstCorpus.Zips(Path.Combine(install, "mods"), DstCorpus.Workshop(install)))
        {
            if (zip?.GetEntry("build.bin") is not { } e)
                continue;
            BuildFile build;
            try
            {
                build = BuildBinary.Read(DstCorpus.ReadAll(e));
            }
            catch (DstFormatException)
            {
                continue; // reported by the round-trip suite
            }
            if (build.Names.Present)
                continue;
            foreach (var s in build.Symbols)
            {
                symbols++;
                named += index.NameOf(s.NameHash) is null ? 0 : 1;
            }
        }
        output.WriteLine($"hashless symbols {symbols}, named from the corpus {named}");
        Assert.True(symbols > 0 && named > 0, $"hashless symbols {symbols}, named {named}");
    }

    // From docs/dforge/notes/2026-10-27-dst-formats-probe.md (Task 1): "A8: exact" or "A8: fallback — <cause>".
    private static bool A8Exact => false;
    private static readonly string A8Cause =
        "the sample zips were not compiled from these exact images and names: Klei's own packer reproduces only 52 of 62 (ghost) and 0 of 153 (esctemplate) stored placements";

    [Fact]
    public void KleiFixtures_ReproduceOrMeetInvariants()
    {
        string install = DstCorpus.RequireInstall();
        // The probe found the sample in the install's mods folder; a workshop copy would live under the workshop root.
        string?[] roots = [Path.Combine(install, "mods"), DstCorpus.Workshop(install)];
        string? item = roots
            .Where(r => r is not null && Directory.Exists(r))
            .SelectMany(r => Directory.EnumerateDirectories(r!))
            .FirstOrDefault(d =>
                Directory.Exists(Path.Combine(d, "exported", "esctemplate"))
                && Directory.EnumerateFiles(Path.Combine(d, "exported", "esctemplate"), "*.scml").Any()
            );
        Assert.True(item is not null, "the extended sample character fixture is not installed in mods or the workshop");
        foreach (string buildName in new[] { "esctemplate", "ghost_esctemplate_build" })
        {
            BuildFile build;
            var storedPages = new List<(int Width, int Height)>();
            using (var zip = ZipFile.OpenRead(Path.Combine(item, "anim", buildName + ".zip")))
            {
                build = BuildBinary.Read(DstCorpus.ReadAll(zip.GetEntry("build.bin")!));
                foreach (string atlasName in build.AtlasNames)
                {
                    var entry =
                        zip.GetEntry(atlasName)
                        ?? zip.Entries.First(e => string.Equals(e.Name, atlasName, StringComparison.OrdinalIgnoreCase));
                    var m0 = KtexFile.Parse(DstCorpus.ReadAll(entry)).Mips[0];
                    storedPages.Add((m0.Width, m0.Height));
                }
            }
            var pngs = Directory
                .EnumerateFiles(Path.Combine(item, "exported", buildName), "*.png", SearchOption.AllDirectories)
                .ToDictionary(
                    p =>
                        (
                            KleiHash.Of(Path.GetFileName(Path.GetDirectoryName(p)!)),
                            Path.GetFileNameWithoutExtension(p).Split('-')[^1]
                        ),
                    p => p
                );
            var images = pngs.Values.ToDictionary(
                p => p,
                p =>
                {
                    var img = PngImage.DecodeRgba8(File.ReadAllBytes(p));
                    return new PackImage(p, img.Width, img.Height, img.Rgba);
                }
            );
            // Klei packs a Python set of image names, so equal-area images can tie in another order there; a mismatch
            // traced only to such a tie is a fallback cause, not a port defect.
            var placements = KleiAtlasPacker.Place(
                images.Values.Select(i => (i.Name, i.Width, i.Height)).ToList(),
                2048,
                false,
                out var pages
            );
            Assert.Equal(storedPages, pages);
            if (!A8Exact)
            {
                output.WriteLine($"{buildName}: A8 falls back to invariants — {A8Cause}");
                foreach (var p in placements)
                    Assert.True(
                        p.X % 4 == 0
                            && p.Y % 4 == 0
                            && p.X + p.Width <= pages[p.Page].Width
                            && p.Y + p.Height <= pages[p.Page].Height,
                        p.Name
                    );
            }
            var byName = placements.ToDictionary(p => p.Name, StringComparer.Ordinal);
            int frames = 0;
            foreach (var s in build.Symbols)
            foreach (var f in s.Frames)
            {
                string path = pngs[(s.NameHash, f.FrameNumber.ToString(CultureInfo.InvariantCulture))];
                var img = images[path];
                var pl = byName[path];
                var (pw, ph) = pages[pl.Page];
                var mine = BuildVertexBuilder.ForFrame(img.Rgba, img.Width, img.Height, f.X, f.Y, pl, pw, ph);
                var stored = build.Vertices.Skip((int)f.VertexStart).Take((int)f.VertexCount).ToList();
                Assert.True(stored.Count == mine.Count, $"{path}: {mine.Count} vertices, Klei stored {stored.Count}");
                for (int i = 0; i < mine.Count; i++)
                    Assert.True(
                        Math.Abs(mine[i].X - stored[i].X) < 1e-4
                            && Math.Abs(mine[i].Y - stored[i].Y) < 1e-4
                            && (!A8Exact || Math.Abs(mine[i].U - stored[i].U) <= 0.5 / pw)
                            && (!A8Exact || Math.Abs(mine[i].V - stored[i].V) <= 0.5 / ph),
                        $"{path} vertex {i}: {mine[i]} vs Klei {stored[i]}"
                    );
                frames++;
            }
            output.WriteLine($"{buildName}: {frames} frames match Klei on vertex counts and positions");
        }
    }
}
