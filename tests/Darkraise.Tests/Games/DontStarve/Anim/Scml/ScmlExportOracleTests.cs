namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Games.DontStarve.Formats;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlExportKit;

[Trait("Category", "Corpus")]
public sealed class ScmlExportOracleTests(ITestOutputHelper output)
{
    private static Animation Retime(Animation v, float rate)
    {
        var r = new Animation
        {
            Name = v.Name,
            Facing = v.Facing,
            BankHash = v.BankHash,
            FrameRate = rate,
        };
        r.Frames.AddRange(v.Frames);
        return r;
    }

    private static void Dump(MemoryExportSink sink, string dir)
    {
        foreach (var (path, bytes) in sink.Files)
        {
            string full = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
    }

    private static void CheckFrame(string where, List<ScmlWant> wanted, AnimFrame actual, List<string> diffs)
    {
        if (wanted.Count != actual.Elements.Count)
        {
            diffs.Add($"{where}: {actual.Elements.Count} elements, expected {wanted.Count}");
            return;
        }
        for (int i = 0; i < wanted.Count; i++)
        {
            var w = wanted[i];
            var e = actual.Elements[i];
            if (w.Symbol != e.SymbolHash || w.Frame != e.SymbolFrame)
                diffs.Add(
                    $"{where} element {i}: symbol/frame {e.SymbolHash:X8}/{e.SymbolFrame}, expected {w.Symbol:X8}/{w.Frame}"
                );
            else if (w.LayerName is { } name && name.IndexOfAny(['0', '1']) < 0 && w.Layer != e.LayerHash)
                diffs.Add($"{where} element {i}: layer {e.LayerHash:X8}, expected {w.Layer:X8} ('{name}')");
            else if (
                Math.Abs(w.A - e.A) > ScmlParity.MatrixTolerance
                || Math.Abs(w.B - e.B) > ScmlParity.MatrixTolerance
                || Math.Abs(w.C - e.C) > ScmlParity.MatrixTolerance
                || Math.Abs(w.D - e.D) > ScmlParity.MatrixTolerance
                || Math.Abs(w.Tx - e.Tx) > ScmlParity.PositionTolerance
                || Math.Abs(w.Ty - e.Ty) > ScmlParity.PositionTolerance
            )
                diffs.Add(
                    $"{where} element {i}: matrix ({e.A},{e.B},{e.C},{e.D},{e.Tx},{e.Ty}), expected ({w.A},{w.B},{w.C},{w.D},{w.Tx},{w.Ty})"
                );
        }
    }

    /// <summary>Exports <paramref name="variants"/>, compiles the export with scml.exe and compares it with the originals.</summary>
    private static List<string> Sweep(
        string label,
        string temp,
        string compiler,
        AnimExportScene scene,
        BuildFile build,
        AnimFile source,
        IReadOnlyList<Animation> variants,
        bool lastPoseOnly
    )
    {
        var diffs = new List<string>();
        var plan = ScmlExport.Plan(scene, build, variants, source, "sample");
        var sink = new MemoryExportSink();
        ScmlExport.Write(plan, sink, CancellationToken.None);
        string dir = Path.Combine(temp, "in-" + label);
        Dump(sink, dir);
        string modDir = Directory.CreateDirectory(Path.Combine(temp, "out-" + label)).FullName;
        var run = ScmlOracle.Compile(compiler, Path.Combine(dir, "sample.scml"), modDir, force: true, ignoreSelfDate: false);
        if (run.ExitCode != 0 || run.ZipPath is null)
        {
            diffs.Add($"{label}: scml.exe refused: {run.Output}");
            return diffs;
        }
        var klei = ScmlParity.ReadZip(run.ZipPath);
        var ordered = variants.Where(v => v.Frames.Count > 0).GroupBy(v => v.BankHash).SelectMany(g => g).ToList();
        if (klei.Anim.Animations.Count != ordered.Count)
        {
            diffs.Add($"{label}: {klei.Anim.Animations.Count} animations, expected {ordered.Count}");
            return diffs;
        }
        var animations = plan.Project.Entities.SelectMany(e => e.Animations).ToList();
        for (int a = 0; a < ordered.Count; a++)
        {
            var v = ordered[a];
            var k = klei.Anim.Animations[a];
            string at = $"{label} '{v.Name}'";
            bool facingSurvives = v.Facing == (AnimFacing)255 || AnimFacingNames.Suffix(v.Facing) is not null;
            if (plan.Losses.DuplicateNames == 0 && (k.Name != v.Name || (facingSurvives && k.Facing != v.Facing)))
                diffs.Add($"{at}: read back as {k.Name}/{k.Facing}");
            var wanted = v.Frames.Select(f => Wanted(f, scene, out _, out _, out _)).ToList();
            if (lastPoseOnly)
            {
                int expectedFrames = animations[a].Length / 25;
                if (k.Frames.Count != expectedFrames)
                    diffs.Add($"{at}: {k.Frames.Count} frames, expected {expectedFrames}");
                else
                {
                    CheckFrame(at + " first frame", wanted[0], k.Frames[0], diffs);
                    CheckFrame(at + " last frame", wanted[^1], k.Frames[^1], diffs);
                }
                continue;
            }
            if (k.Frames.Count != v.Frames.Count)
            {
                diffs.Add($"{at}: {k.Frames.Count} frames, expected {v.Frames.Count}");
                continue;
            }
            for (int f = 0; f < v.Frames.Count; f++)
                CheckFrame($"{at} frame {f}", wanted[f], k.Frames[f], diffs);
        }
        return diffs;
    }

    private static Animation[] Fixtures() =>
        [
            // a sheared element
            Variant(
                "shear",
                AnimFacing.Down,
                40,
                Frame(Matrix("head", "front", 0, new AnimDecomposition(15, 1.2f, 0.8f, 20), 4, -6)),
                Frame(Matrix("head", "front", 0, new AnimDecomposition(15, 1.2f, 0.8f, 20), 8, -6))
            ),
            // a mirrored element
            Variant(
                "mirror",
                AnimFacing.Up,
                40,
                Frame(Matrix("arm", "front", 0, new AnimDecomposition(0, 1, -1, 0), 3, 5)),
                Frame(Matrix("arm", "front", 0, new AnimDecomposition(20, 1, -1, 0), 3, 9))
            ),
            // a symbol-frame switch between frames with different pivots (arm #0 pivots at 3/-2, arm #1 at 0/0)
            Variant(
                "switch",
                AnimFacing.Left | AnimFacing.Right,
                40,
                Frame(El("arm", "front", 0, 10, 10)),
                Frame(El("arm", "front", 1, 12, 10)),
                Frame(El("arm", "front", 0, 14, 10))
            ),
            // a track with a gap
            Variant(
                "gap",
                (AnimFacing)255,
                40,
                Frame(El("arm", "front", 0, 1, 1), El("head", "back", 0)),
                Frame(El("arm", "front", 0, 2, 1), El("head", "back", 0)),
                Frame(El("head", "back", 0)),
                Frame(El("arm", "front", 0, 4, 1), El("head", "back", 0))
            ),
            // a track first drawn on the last frame
            Variant(
                "lastdraw",
                (AnimFacing)255,
                40,
                Frame(El("head", "back", 0)),
                Frame(El("head", "back", 0)),
                Frame(El("head", "back", 0)),
                Frame(El("arm", "front", 0, 7, 7), El("head", "back", 0))
            ),
            // a one-frame animation
            Variant("one", (AnimFacing)255, 40, Frame(El("arm", "front", 0, 5, 5))),
            // non-contiguous frame numbers (slab has frames 0 and 5; 1 is covered by 0)
            Variant(
                "noncontig",
                (AnimFacing)255,
                40,
                Frame(El("slab", "front", 0)),
                Frame(El("slab", "front", 5)),
                Frame(El("slab", "front", 1))
            ),
        ];

    [Fact]
    public void A5_FixturesCompileToTheShearFreeOriginals()
    {
        ScmlOracle.RequireCompiler();
        string temp = DstCorpus.TempDir("scml-export-fixtures");
        List<string> diffs;
        try
        {
            var kit = new ScmlExportKit();
            var variants = Fixtures();
            diffs = Sweep(
                "fixtures",
                temp,
                ScmlOracle.CopyCompiler(temp),
                kit.Scene(),
                kit.Build,
                kit.Source(variants),
                variants,
                lastPoseOnly: false
            );
        }
        finally
        {
            ScmlRuleCaseTests.TryDelete(temp);
        }
        Assert.True(diffs.Count == 0, string.Join(Environment.NewLine, diffs.Take(20)));
    }

    [Fact]
    public void A5_ThirtyFpsExportShowsTheLastPoseOnItsLastFrame()
    {
        ScmlOracle.RequireCompiler();
        string temp = DstCorpus.TempDir("scml-export-30");
        List<string> diffs;
        try
        {
            var kit = new ScmlExportKit();
            var variants = new[]
            {
                Variant(
                    "walk",
                    AnimFacing.Down,
                    30,
                    Frame(El("arm", "front", 0, 0, 0)),
                    Frame(El("arm", "front", 0, 10, 0)),
                    Frame(El("arm", "front", 0, 20, 0)),
                    Frame(El("arm", "front", 0, 30, 0))
                ),
                Variant(
                    "tick",
                    (AnimFacing)255,
                    60,
                    Frame(El("arm", "front", 0, 0, 0)),
                    Frame(El("arm", "front", 0, 5, 0)),
                    Frame(El("arm", "front", 0, 9, 0))
                ),
            };
            diffs = Sweep(
                "thirty",
                temp,
                ScmlOracle.CopyCompiler(temp),
                kit.Scene(),
                kit.Build,
                kit.Source(variants),
                variants,
                lastPoseOnly: true
            );
        }
        finally
        {
            ScmlRuleCaseTests.TryDelete(temp);
        }
        Assert.True(diffs.Count == 0, string.Join(Environment.NewLine, diffs.Take(20)));
    }

    [Fact]
    public void A5_VanillaSampleRetimedTo40FpsCompilesToTheShearFreeOriginals()
    {
        string install = DstCorpus.RequireInstall();
        ScmlOracle.RequireCompiler();
        string temp = DstCorpus.TempDir("scml-export-vanilla");
        var diffs = new List<string>();
        int sampled = 0,
            seen = 0;
        try
        {
            string compiler = ScmlOracle.CopyCompiler(temp);
            foreach (
                string path in Directory
                    .EnumerateFiles(Path.Combine(install, "data", "anim"), "*.zip", SearchOption.AllDirectories)
                    .Order(StringComparer.Ordinal)
            )
            {
                if (sampled >= 8)
                    break;
                if (seen++ % 11 != 0)
                    continue;
                using var zip = ZipFile.OpenRead(path);
                if (zip.GetEntry("anim.bin") is not { } animEntry || zip.GetEntry("build.bin") is not { } buildEntry)
                    continue;
                var anim = AnimBinary.Read(DstCorpus.ReadAll(animEntry));
                var build = BuildBinary.Read(DstCorpus.ReadAll(buildEntry));
                var pages = new List<BuildPagePixels>();
                foreach (string name in build.AtlasNames)
                    if (zip.GetEntry(name) is { } pageEntry)
                        pages.Add(BuildPagePixels.FromKtex(KtexFile.Parse(DstCorpus.ReadAll(pageEntry))));
                if (pages.Count != build.AtlasNames.Count)
                    continue;
                string? NameOf(uint h) =>
                    build.Names.TryGetName(h, out string? n) ? n
                    : anim.Names.TryGetName(h, out string? m) ? m
                    : null;
                var scene = new AnimExportScene(
                    MapSource.Of(build, new PageSet(pages), path),
                    new HashSet<uint>(),
                    new HashSet<uint>(),
                    null,
                    NameOf
                );
                var variants = anim
                    .Animations.Where(a => a.Frames.Count is >= 1 and <= 30 && a.FrameRate > 0)
                    .Take(3)
                    .Select(a => Retime(a, 40))
                    .ToList();
                if (variants.Count == 0 || ScmlExport.Plan(scene, build, variants, anim, "sample").Losses.HashOnlyNames > 0)
                    continue;
                sampled++;
                diffs.AddRange(Sweep("vanilla" + sampled, temp, compiler, scene, build, anim, variants, lastPoseOnly: false));
            }
        }
        finally
        {
            ScmlRuleCaseTests.TryDelete(temp);
        }
        output.WriteLine($"sampled {sampled} zips, {diffs.Count} differences");
        Assert.True(sampled > 0, "no vanilla zip qualified for the sample");
        Assert.True(diffs.Count == 0, string.Join(Environment.NewLine, diffs.Take(20)));
    }
}
