namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Formats;

internal sealed record OracleZip(AnimFile Anim, BuildFile Build, IReadOnlyList<KtexFile> Pages);

internal static partial class ScmlParity
{
    public const float MatrixTolerance = 1e-4f;
    public const float PositionTolerance = 1e-3f;
    public const float BoundsTolerance = 1e-2f;

    public static OracleZip ReadZip(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var anim = AnimBinary.Read(DstCorpus.ReadAll(zip.GetEntry("anim.bin")!));
        var build = BuildBinary.Read(DstCorpus.ReadAll(zip.GetEntry("build.bin")!));
        var pages = build.AtlasNames.Select(n => KtexFile.Parse(DstCorpus.ReadAll(zip.GetEntry(n)!))).ToList();
        return new OracleZip(anim, build, pages);
    }

    public static IReadOnlyList<BuildPagePixels?> PageList(IReadOnlyList<KtexFile> pages) =>
        pages.Select(p => (BuildPagePixels?)BuildPagePixels.FromKtex(p)).ToList();

    public static ScmlImportResult CompileFile(
        string scmlPath,
        out ScmlProject project,
        ScmlRecord? restore = null,
        bool composeOnly = false
    )
    {
        string dir = Path.GetDirectoryName(scmlPath)!;
        using (var stream = File.OpenRead(scmlPath))
            project = ScmlReader.Read(stream, Path.GetFileName(scmlPath));
        return ScmlImport.Compile(
            project,
            Path.GetFileName(scmlPath),
            rel =>
            {
                string full = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                return File.Exists(full) ? File.ReadAllBytes(full) : null;
            },
            restore,
            new ScmlImportOptions(ComposeOnly: composeOnly),
            CancellationToken.None
        );
    }

    public static string WriteProject(string dir, ScmlProject project, string stem = "rulecase")
    {
        Directory.CreateDirectory(dir);
        foreach (var (path, bytes) in ScmlImportKit.ImagesFor(project))
        {
            string full = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
        string scml = Path.Combine(dir, stem + ".scml");
        using (var stream = File.Create(scml))
            ScmlWriter.Write(stream, project);
        return scml;
    }

    public static string CopiedScml(string copyResult, string original) =>
        copyResult.EndsWith(".scml", StringComparison.OrdinalIgnoreCase)
            ? copyResult
            : Directory.EnumerateFiles(copyResult, Path.GetFileName(original), SearchOption.AllDirectories).First();

    public static string SymbolName(ScmlFolder folder) =>
        folder.Name.TrimStart('/') is { Length: > 0 } n ? n : $"symbol{folder.Id}";

    public static string BaseName(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.LastIndexOf('.');
        return dot >= 0 ? name[..dot] : name;
    }

    public static HashSet<string> DuplicateBaseNames(ScmlProject project) =>
        project
            .Folders.SelectMany(f => f.Files)
            .GroupBy(f => BaseName(f.Name), StringComparer.Ordinal)
            .Where(g => g.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

    public static ScmlFile? FileOf(ScmlProject project, uint symbolHash, uint frameNumber) =>
        project
            .Folders.Where(f => KleiHash.Of(SymbolName(f)) == symbolHash)
            .SelectMany(f => f.Files)
            .FirstOrDefault(f => f.Id == (int)frameNumber);

    /// <summary>Differences between our baked animations and scml.exe's, empty when they agree (spec A1).</summary>
    public static List<string> CompareAnim(
        AnimFile ours,
        AnimFile klei,
        BuildFile kleiBuild,
        IReadOnlySet<string> skipLayerFor,
        out int boundsSkipped
    )
    {
        var diffs = new List<string>();
        boundsSkipped = 0;
        var frameCounts = new Dictionary<uint, int>();
        foreach (var s in kleiBuild.Symbols)
            frameCounts[s.NameHash] = frameCounts.GetValueOrDefault(s.NameHash) + s.Frames.Count;
        if (ours.Animations.Count != klei.Animations.Count)
        {
            diffs.Add($"animations: ours {ours.Animations.Count}, scml.exe {klei.Animations.Count}");
            return diffs;
        }
        for (int i = 0; i < klei.Animations.Count; i++)
        {
            Animation o = ours.Animations[i],
                k = klei.Animations[i];
            string at = $"animation {i} '{k.Name}'";
            if (
                o.Name != k.Name
                || o.Facing != k.Facing
                || o.BankHash != k.BankHash
                || Math.Abs(o.FrameRate - k.FrameRate) > 1e-3f
                || o.Frames.Count != k.Frames.Count
            )
            {
                diffs.Add(
                    $"{at}: ours {o.Name}/{o.Facing}/{o.BankHash:X8}/{o.FrameRate}/{o.Frames.Count} frames, scml.exe {k.Name}/{k.Facing}/{k.BankHash:X8}/{k.FrameRate}/{k.Frames.Count} frames"
                );
                continue;
            }
            bool layers = !skipLayerFor.Contains(k.Name);
            for (int f = 0; f < k.Frames.Count; f++)
            {
                AnimFrame fo = o.Frames[f],
                    fk = k.Frames[f];
                string where = $"{at} frame {f}";
                if (fo.Elements.Count != fk.Elements.Count)
                {
                    diffs.Add($"{where}: ours {fo.Elements.Count} elements, scml.exe {fk.Elements.Count}");
                    continue;
                }
                for (int e = 0; e < fk.Elements.Count; e++)
                {
                    AnimElement a = fo.Elements[e],
                        b = fk.Elements[e];
                    if (a.SymbolHash != b.SymbolHash || a.SymbolFrame != b.SymbolFrame || (layers && a.LayerHash != b.LayerHash))
                        diffs.Add(
                            $"{where} element {e}: ours {a.SymbolHash:X8}/{a.SymbolFrame}/{a.LayerHash:X8}, scml.exe {b.SymbolHash:X8}/{b.SymbolFrame}/{b.LayerHash:X8}"
                        );
                    else if (
                        Math.Abs(a.A - b.A) > MatrixTolerance
                        || Math.Abs(a.B - b.B) > MatrixTolerance
                        || Math.Abs(a.C - b.C) > MatrixTolerance
                        || Math.Abs(a.D - b.D) > MatrixTolerance
                        || Math.Abs(a.Tx - b.Tx) > PositionTolerance
                        || Math.Abs(a.Ty - b.Ty) > PositionTolerance
                        || Math.Abs(a.Z - b.Z) > 1e-4f
                    )
                        diffs.Add(
                            $"{where} element {e}: ours ({a.A},{a.B},{a.C},{a.D},{a.Tx},{a.Ty},z {a.Z}), scml.exe ({b.A},{b.B},{b.C},{b.D},{b.Tx},{b.Ty},z {b.Z})"
                        );
                }
                // main.cpp 1053-1077: scml.exe writes an uninitialised box (stack garbage) for a frame none of whose
                // written elements (alpha >= 0.5) names a build symbol holding that frame index; only then is there
                // nothing to compare, whatever box we wrote.
                if (!fk.Elements.Any(el => frameCounts.TryGetValue(el.SymbolHash, out int count) && el.SymbolFrame < count))
                    boundsSkipped++;
                else if (
                    Math.Abs(fo.X - fk.X) > BoundsTolerance
                    || Math.Abs(fo.Y - fk.Y) > BoundsTolerance
                    || Math.Abs(fo.Width - fk.Width) > BoundsTolerance
                    || Math.Abs(fo.Height - fk.Height) > BoundsTolerance
                )
                    diffs.Add(
                        $"{where} bounds: ours ({fo.X},{fo.Y},{fo.Width},{fo.Height}), scml.exe ({fk.X},{fk.Y},{fk.Width},{fk.Height})"
                    );
            }
        }
        return diffs;
    }

    /// <summary>Differences between two builds' symbols and frames (spec A2, geometry only).</summary>
    public static List<string> CompareBuild(BuildFile ours, BuildFile klei)
    {
        var diffs = new List<string>();
        static Dictionary<uint, List<BuildSymbolFrame>> Frames(BuildFile b) =>
            b
                .Symbols.GroupBy(s => s.NameHash)
                .ToDictionary(g => g.Key, g => g.SelectMany(s => s.Frames).OrderBy(f => f.FrameNumber).ToList());
        var o = Frames(ours);
        var k = Frames(klei);
        foreach (uint hash in k.Keys.Except(o.Keys))
            diffs.Add($"symbol {hash:X8}: only in scml.exe's build");
        foreach (uint hash in o.Keys.Except(k.Keys))
            diffs.Add($"symbol {hash:X8}: only in ours");
        foreach (uint hash in o.Keys.Intersect(k.Keys))
        {
            if (o[hash].Count != k[hash].Count)
            {
                diffs.Add($"symbol {hash:X8}: ours {o[hash].Count} frames, scml.exe {k[hash].Count}");
                continue;
            }
            for (int i = 0; i < o[hash].Count; i++)
            {
                var a = o[hash][i];
                var b = k[hash][i];
                if (
                    a.FrameNumber != b.FrameNumber
                    || a.Duration != b.Duration
                    || Math.Abs(a.X - b.X) > 1e-3f
                    || Math.Abs(a.Y - b.Y) > 1e-3f
                    || Math.Abs(a.Width - b.Width) > 1e-3f
                    || Math.Abs(a.Height - b.Height) > 1e-3f
                )
                    diffs.Add(
                        $"symbol {hash:X8} frame {b.FrameNumber}: ours ({a.FrameNumber},{a.Duration},{a.X},{a.Y},{a.Width},{a.Height}), scml.exe ({b.FrameNumber},{b.Duration},{b.X},{b.Y},{b.Width},{b.Height})"
                    );
            }
        }
        return diffs;
    }

    /// <summary>Largest per-channel difference between a stored frame and its source PNG, premultiplied; <see cref="int.MaxValue"/> when the sizes differ.</summary>
    public static int MaxPixelDifference(
        BuildFile build,
        IReadOnlyList<BuildPagePixels?> pages,
        BuildSymbolFrame frame,
        byte[] png
    )
    {
        var source = PngImage.DecodeRgba8(png);
        var stored = BuildFrameImage.Extract(build, frame, pages, 1f);
        if (stored.Width != source.Width || stored.Height != source.Height)
            return int.MaxValue;
        var expected = (byte[])source.Rgba.Clone();
        KtexPixels.Premultiply(expected);
        int max = 0;
        for (int i = 0; i < expected.Length; i++)
            max = Math.Max(max, Math.Abs(expected[i] - stored.Premultiplied[i]));
        return max;
    }

    public static string? OracleCause(string output)
    {
        foreach (string line in output.Split('\n'))
        {
            int at = line.IndexOf("ERROR:", StringComparison.Ordinal);
            if (at >= 0)
                return Normalize(line[(at + 6)..]);
        }
        return null;
    }

    public static bool SameCause(string ours, string? oracleCause)
    {
        if (oracleCause is null)
            return false;
        string o = Normalize(ours);
        return o == oracleCause
            || o.Contains(oracleCause, StringComparison.Ordinal)
            || oracleCause.Contains(o, StringComparison.Ordinal);
    }

    // scml.exe writes no animation.xml when no animation is valid (main.cpp:2514); zipanim.py then fails and prints only "Command failed!".
    public static bool IsNoAnimationRefusal(string ours, string output) =>
        ours.EndsWith(
            " has no animation longer than 25 ms with a timeline; Klei's compiler writes no zip for it.",
            StringComparison.Ordinal
        )
        && OracleCause(output) == "command failed!"
        && output.Contains("animation.xml", StringComparison.Ordinal);

    private static string Normalize(string text) => text.Replace("'", "").Trim().TrimEnd('.').ToLowerInvariant();
}
