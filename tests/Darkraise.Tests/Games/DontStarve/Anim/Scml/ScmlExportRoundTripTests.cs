namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Scml;

[Trait("Category", "Corpus")]
public sealed class ScmlExportRoundTripTests(ITestOutputHelper output)
{
    // An element whose shear-free recompose differs from the original by just under 1e-4 counts as unsheared, so Wanted
    // returns the original while Restore rebuilds the shear-free matrix; the extra 1e-6 covers single-precision recompose noise.
    private const float MatrixTolerance = 1e-4f + 1e-6f;

    private static readonly ConcurrentDictionary<(int, int), byte[]> Blank = new();

    private static byte[] BlankPng(int width, int height) =>
        Blank.GetOrAdd((width, height), s => ScmlImportKit.SolidPng(s.Item1, s.Item2, 0, 0, 0, 0));

    private sealed class Tally
    {
        public int Zips,
            Animations,
            Elements,
            NoBuild,
            EmptyZips,
            BadRate,
            Unreadable,
            HashOnlySymbols,
            Undrawn,
            UndrawnZips;
        public long Degenerate,
            Uncovered,
            Sheared,
            Events;
        public readonly List<string> Mismatches = [];

        public void Mismatch(string text)
        {
            if (Mismatches.Count < 200)
                Mismatches.Add(text);
        }
    }

    private static byte[]? Entry(ZipArchive zip, string name) => zip.GetEntry(name) is { } e ? DstCorpus.ReadAll(e) : null;

    private static IEnumerable<(string Label, byte[]? Anim, byte[]? Build)> Zips(string install)
    {
        foreach (var (path, zip, _) in DstCorpus.Zips(Path.Combine(install, "data", "anim")))
            if (zip is not null)
                yield return (path, Entry(zip, "anim.bin"), Entry(zip, "build.bin"));
        string bundle = Path.Combine(install, "data", "databundles", "anim_dynamic.zip");
        if (!File.Exists(bundle))
            yield break;
        using var outer = ZipFile.OpenRead(bundle);
        foreach (var entry in outer.Entries.Where(e => e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
        {
            using var inner = new ZipArchive(new MemoryStream(DstCorpus.ReadAll(entry)), ZipArchiveMode.Read);
            yield return (bundle + "!" + entry.FullName, Entry(inner, "anim.bin"), Entry(inner, "build.bin"));
        }
    }

    [Fact]
    public void A4_EveryVanillaAnimExportsToScmlAndRestoresInMemory()
    {
        string install = DstCorpus.RequireInstall();
        var snapshot = DstCorpus.Snapshot(Path.Combine(install, "data"));
        var t = new Tally();

        // Builds without vertices: the export reads symbol frames only, and whole builds would not fit in memory together.
        var builds = new Dictionary<string, BuildFile>(StringComparer.Ordinal);
        foreach (var (_, _, buildBytes) in Zips(install))
        {
            if (buildBytes is null)
                continue;
            try
            {
                var b = BuildBinary.Read(buildBytes);
                b.Vertices.Clear();
                builds.TryAdd(b.Name, b);
            }
            catch (DstFormatException) { }
        }

        foreach (var (label, animBytes, buildBytes) in Zips(install))
        {
            if (animBytes is null)
                continue;
            try
            {
                var anim = AnimBinary.Read(animBytes);
                BuildFile? build = null;
                if (buildBytes is not null)
                {
                    build = BuildBinary.Read(buildBytes);
                    build.Vertices.Clear();
                }
                else if (anim.Animations.Count > 0 && anim.Names.TryGetName(anim.Animations[0].BankHash, out string? bank))
                    builds.TryGetValue(bank, out build);
                if (build is null)
                {
                    t.NoBuild++;
                    continue;
                }
                Verify(label, anim, build, t);
            }
            catch (DstFormatException)
            {
                t.Unreadable++;
            }
        }

        string head =
            $"zips {t.Zips}, animations {t.Animations}, elements {t.Elements}, no build {t.NoBuild}, empty {t.EmptyZips}, bad rate {t.BadRate}, unreadable {t.Unreadable}, undrawn animations {t.Undrawn}, undrawn zips {t.UndrawnZips}; degenerate {t.Degenerate}, uncovered {t.Uncovered}, sheared {t.Sheared}, events {t.Events}, hash-only build symbols skipped {t.HashOnlySymbols}; mismatches {t.Mismatches.Count}";
        DstCorpus.WriteReport("scml-roundtrip", head + Environment.NewLine + string.Join(Environment.NewLine, t.Mismatches));
        output.WriteLine(head);
        Assert.True(t.Zips > 0, "no zip was exported: " + head);
        Assert.True(t.Mismatches.Count == 0, head + Environment.NewLine + string.Join(Environment.NewLine, t.Mismatches.Take(20)));
        snapshot.AssertUnchanged();
    }

    private static void Verify(string label, AnimFile anim, BuildFile build, Tally t)
    {
        var variants = anim.Animations.Where(a => a.Frames.Count > 0).ToList();
        if (variants.Count == 0)
        {
            t.EmptyZips++;
            return;
        }
        if (variants.Any(v => !float.IsFinite(v.FrameRate) || v.FrameRate <= 0))
        {
            t.BadRate++;
            return;
        }
        string? NameOf(uint h) => build.Names.TryGetName(h, out string? n) ? n : anim.Names.TryGetName(h, out string? m) ? m : null;
        var scene = new AnimExportScene(
            MapSource.Of(build, new PageSet([]), "corpus"),
            new HashSet<uint>(),
            new HashSet<uint>(),
            null,
            NameOf
        );
        var plan = ScmlExport.Plan(scene, build, variants, anim, "x");

        // The files in memory, as an export would leave them.
        using var scml = new MemoryStream();
        ScmlWriter.Write(scml, plan.Project);
        scml.Position = 0;
        var project = ScmlReader.Read(scml, "x.scml");
        using var json = new MemoryStream();
        plan.Record.Write(json);
        json.Position = 0;
        var record = ScmlRecord.TryRead(json, out string? warning);
        if (record is null)
        {
            t.Mismatch($"{label}: record unreadable: {warning}");
            return;
        }
        var sizes = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        foreach (var file in project.Folders.SelectMany(f => f.Files))
            sizes.TryAdd(file.Name, (Math.Max(1, file.Width), Math.Max(1, file.Height)));
        var grouped = variants.GroupBy(v => v.BankHash).SelectMany(g => g).ToList();
        var exported = project.Entities.SelectMany(e => e.Animations).ToList();
        if (exported.Count != grouped.Count)
        {
            t.Mismatch($"{label}: the project holds {exported.Count} animations for {grouped.Count} variants");
            return;
        }
        // Klei's is_valid_animation (R1) skips an animation with no timeline: one whose every element is uncovered or degenerate.
        var expected = grouped.Where((_, i) => exported[i].Timelines.Count > 0).ToList();
        var undrawn = grouped.Where((_, i) => exported[i].Timelines.Count == 0).ToList();
        t.Undrawn += undrawn.Count;
        int uncoveredTotal = 0,
            degenerateTotal = 0,
            shearedTotal = 0,
            eventsTotal = 0;
        foreach (var u in undrawn)
            foreach (var frame in u.Frames)
            {
                _ = ScmlExportKit.Wanted(frame, scene, out int unc, out int deg, out int shear);
                (uncoveredTotal, degenerateTotal, shearedTotal) = (uncoveredTotal + unc, degenerateTotal + deg, shearedTotal + shear);
                eventsTotal += frame.Events.Count;
            }
        if (expected.Count == 0)
        {
            // ScmlImport refuses a project with no valid animation (ruling 5-Q1), so there is nothing to compile.
            t.UndrawnZips++;
            t.Uncovered += uncoveredTotal;
            t.Degenerate += degenerateTotal;
            t.Sheared += shearedTotal;
            t.Events += eventsTotal;
            return;
        }
        ScmlImportResult result;
        try
        {
            result = ScmlImport.Compile(
                project,
                "x.scml",
                path => sizes.TryGetValue(path, out var s) ? BlankPng(s.Item1, s.Item2) : null,
                record,
                new ScmlImportOptions(ComposeOnly: true),
                CancellationToken.None
            );
        }
        catch (ScmlFormatException ex)
        {
            t.Zips++;
            t.Mismatch($"{label}: compile refused: {ex.Message}");
            return;
        }
        t.Zips++;

        if (result.Restore is null || result.Restore.Restored != result.Restore.Total || result.Anim.Animations.Count != expected.Count)
        {
            t.Mismatch($"{label}: restored {result.Restore?.Restored}/{result.Restore?.Total}, animations {result.Anim.Animations.Count} of {expected.Count}");
            return;
        }
        for (int i = 0; i < expected.Count; i++)
        {
            Animation v = expected[i],
                a = result.Anim.Animations[i];
            t.Animations++;
            string at = $"{label} '{v.Name}'";
            if (a.Name != v.Name || a.Facing != v.Facing || a.BankHash != v.BankHash || a.FrameRate != v.FrameRate || a.Frames.Count != v.Frames.Count)
            {
                t.Mismatch($"{at}: header differs ({a.Name}/{a.Facing}/{a.BankHash:X8}/{a.FrameRate}/{a.Frames.Count})");
                continue;
            }
            for (int f = 0; f < v.Frames.Count; f++)
            {
                var want = ScmlExportKit.Wanted(v.Frames[f], scene, out int unc, out int deg, out int shear);
                (uncoveredTotal, degenerateTotal, shearedTotal) = (uncoveredTotal + unc, degenerateTotal + deg, shearedTotal + shear);
                eventsTotal += v.Frames[f].Events.Count;
                var got = a.Frames[f];
                if (
                    !got.Events.SequenceEqual(v.Frames[f].Events)
                    || Math.Abs(got.X - v.Frames[f].X) > 1e-4f
                    || Math.Abs(got.Y - v.Frames[f].Y) > 1e-4f
                    || Math.Abs(got.Width - v.Frames[f].Width) > 1e-4f
                    || Math.Abs(got.Height - v.Frames[f].Height) > 1e-4f
                )
                {
                    t.Mismatch($"{at} frame {f}: events or bounds differ");
                    continue;
                }
                if (got.Elements.Count != want.Count)
                {
                    t.Mismatch($"{at} frame {f}: {got.Elements.Count} elements, expected {want.Count}");
                    continue;
                }
                t.Elements += want.Count;
                for (int e = 0; e < want.Count; e++)
                {
                    var w = want[e];
                    var g = got.Elements[e];
                    if (
                        g.SymbolHash != w.Symbol
                        || g.SymbolFrame != w.Frame
                        || g.LayerHash != w.Layer
                        || Math.Abs(g.A - w.A) > MatrixTolerance
                        || Math.Abs(g.B - w.B) > MatrixTolerance
                        || Math.Abs(g.C - w.C) > MatrixTolerance
                        || Math.Abs(g.D - w.D) > MatrixTolerance
                        || Math.Abs(g.Tx - w.Tx) > 1e-3f
                        || Math.Abs(g.Ty - w.Ty) > 1e-3f
                    )
                    {
                        t.Mismatch($"{at} frame {f} element {e}: differs from the original");
                        break;
                    }
                }
            }
        }
        t.Uncovered += uncoveredTotal;
        t.Degenerate += degenerateTotal;
        t.Sheared += shearedTotal;
        t.Events += eventsTotal;
        if (plan.Losses.Uncovered != uncoveredTotal || plan.Losses.Degenerate != degenerateTotal || plan.Losses.Sheared != shearedTotal || plan.Losses.Events != eventsTotal)
            t.Mismatch($"{label}: loss counts {plan.Losses.Uncovered}/{plan.Losses.Degenerate}/{plan.Losses.Sheared}/{plan.Losses.Events} differ from {uncoveredTotal}/{degenerateTotal}/{shearedTotal}/{eventsTotal}");

        var source = build.Symbols.GroupBy(s => s.NameHash).ToDictionary(g => g.Key, g => g.SelectMany(s => s.Frames).Select(f => (f.FrameNumber, f.Duration)).OrderBy(x => x.FrameNumber).ToArray());
        var built = result.Build.Symbols.GroupBy(s => s.NameHash).ToDictionary(g => g.Key, g => g.SelectMany(s => s.Frames).Select(f => (f.FrameNumber, f.Duration)).OrderBy(x => x.FrameNumber).ToArray());
        int hashOnly = source.Keys.Count(h => NameOf(h) is null);
        t.HashOnlySymbols += hashOnly;
        // The export pads every symbol to files 0 … max (Task 7), so the build also holds the gap numbers.
        foreach (var (hash, frames) in source.Where(s => NameOf(s.Key) is not null))
        {
            var numbers = frames.Select(f => f.FrameNumber).ToHashSet();
            uint[] gaps =
                frames.Length == 0
                    ? Array.Empty<uint>()
                    : Enumerable.Range(0, (int)frames.Max(f => f.FrameNumber) + 1).Select(n => (uint)n).Where(n => !numbers.Contains(n)).ToArray();
            if (
                !built.TryGetValue(hash, out var have)
                || !have.Where(f => numbers.Contains(f.FrameNumber)).SequenceEqual(frames)
                || !have.Where(f => !numbers.Contains(f.FrameNumber)).Select(f => f.FrameNumber).SequenceEqual(gaps)
            )
                t.Mismatch($"{label}: build symbol {NameOf(hash)} differs");
        }
        if (built.Count - source.Count(s => NameOf(s.Key) is not null) != hashOnly)
            t.Mismatch($"{label}: build holds {built.Count} symbols for {source.Count} source symbols ({hashOnly} hash-only)");
    }
}
