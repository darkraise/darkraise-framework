namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Testing;

[Trait("Category", "Corpus")]
public class ScmlBaselineTests(ITestOutputHelper output)
{
    private sealed record SourceFile(string Symbol, int Id, string Name);

    private sealed record Row(
        string Project,
        int Exit,
        string Refusal,
        int Animations,
        int Frames,
        int DotDotPaths,
        int DuplicateBaseNames,
        int UnnamedTimelines,
        int BoneTimelines,
        int Compared,
        int SizeMismatches,
        int DuplicateSkipped,
        int Unreadable,
        int MaxChannelDiff,
        double Seconds
    );

    [Fact]
    public void Baseline_CompilesEveryCorpusProject_AndMeasuresKleisFramesAgainstTheirPngs()
    {
        var projects = ScmlCorpus.Projects();
        string compiler = ScmlOracle.CopyCompiler(Path.Combine(Path.GetTempPath(), "dst-formats-tests"));
        var snapshot = DstCorpus.Snapshot(Outermost(projects.Select(p => Path.GetDirectoryName(p)!)).ToArray());
        var rows = new List<Row>();
        foreach (string project in projects)
        {
            var clock = Stopwatch.StartNew();
            string work = DstCorpus.TempDir("scml-baseline");
            string scml = ScmlCorpus.CopyProject(project, work);
            var run = ScmlOracle.Compile(compiler, scml, Path.Combine(work, "mod"), force: true, ignoreSelfDate: false);
            rows.Add(Measure(project, scml, run, clock.Elapsed.TotalSeconds));
        }

        var report = new StringBuilder();
        report.AppendLine(
            "project | exit | animations | frames | '..' paths | duplicate base names | unnamed timelines | bone timelines | frames compared | size mismatches | duplicate skipped | unreadable PNGs | max channel diff | seconds | refusal"
        );
        foreach (var r in rows)
            report.AppendLine(
                string.Join(
                    " | ",
                    r.Project,
                    r.Exit.ToString(CultureInfo.InvariantCulture),
                    r.Animations.ToString(CultureInfo.InvariantCulture),
                    r.Frames.ToString(CultureInfo.InvariantCulture),
                    r.DotDotPaths.ToString(CultureInfo.InvariantCulture),
                    r.DuplicateBaseNames.ToString(CultureInfo.InvariantCulture),
                    r.UnnamedTimelines.ToString(CultureInfo.InvariantCulture),
                    r.BoneTimelines.ToString(CultureInfo.InvariantCulture),
                    r.Compared.ToString(CultureInfo.InvariantCulture),
                    r.SizeMismatches.ToString(CultureInfo.InvariantCulture),
                    r.DuplicateSkipped.ToString(CultureInfo.InvariantCulture),
                    r.Unreadable.ToString(CultureInfo.InvariantCulture),
                    r.MaxChannelDiff.ToString(CultureInfo.InvariantCulture),
                    r.Seconds.ToString("0.0", CultureInfo.InvariantCulture),
                    r.Refusal
                )
            );
        int bound = rows.Max(r => r.MaxChannelDiff);
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"A2 bound (largest per-channel difference between Klei's frames and their PNGs): {bound}"
        );
        DstCorpus.WriteReport("scml-baseline", report.ToString());
        output.WriteLine(report.ToString());

        Assert.Equal(projects.Count, rows.Count);
        Assert.True(
            rows.Sum(r => r.DotDotPaths) == 0,
            "A corpus SCML names an image path containing '..'; spec R3 refuses such paths, so R3 needs a ruling before Task 2."
        );
        Assert.True(rows.Any(r => r.Exit == 0 && r.Compared > 0), "no project compiled with frames that could be compared");
        Assert.All(
            rows.Where(r => r.Exit != 0),
            r => Assert.False(string.IsNullOrEmpty(r.Refusal), $"{r.Project} exited {r.Exit} without an ERROR line")
        );
        Assert.InRange(bound, 0, 255);
        snapshot.AssertUnchanged();
    }

    private static Row Measure(string project, string scml, ScmlOracleRun run, double seconds)
    {
        string dir = Path.GetDirectoryName(scml)!;
        var xml = XDocument.Load(scml);
        var files = xml.Descendants("folder")
            .SelectMany(folder =>
                folder
                    .Elements("file")
                    .Select(file => new SourceFile(
                        SymbolName(folder),
                        (int?)file.Attribute("id") ?? 0,
                        (string?)file.Attribute("name") ?? ""
                    ))
            )
            .ToList();
        int dotDot = files.Count(f => f.Name.Split('/', '\\').Contains(".."));
        var sharing = files
            .GroupBy(f => BaseName(f.Name))
            .Where(g => g.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() > 1)
            .ToList();
        int unnamed = xml.Descendants("timeline").Count(t => t.Attribute("name") is null);
        int bones = xml.Descendants("timeline").Count(t => (string?)t.Attribute("object_type") == "bone");
        string refusal = run.Output.Split('\n').FirstOrDefault(l => l.StartsWith("ERROR:", StringComparison.Ordinal)) ?? "";
        int animations = 0,
            frames = 0,
            compared = 0,
            mismatched = 0,
            skipped = 0,
            unreadable = 0,
            maxDiff = 0;
        if (run.ExitCode == 0 && run.ZipPath is not null)
        {
            using var zip = ZipFile.OpenRead(run.ZipPath);
            var anim = AnimBinary.Read(DstCorpus.ReadAll(zip.GetEntry("anim.bin")!));
            var build = BuildBinary.Read(DstCorpus.ReadAll(zip.GetEntry("build.bin")!));
            animations = anim.Animations.Count;
            frames = anim.Animations.Sum(a => a.Frames.Count);
            var pages = build
                .AtlasNames.Select(n => BuildPagePixels.FromKtex(KtexFile.Parse(DstCorpus.ReadAll(zip.GetEntry(n)!))))
                .ToList();
            var byFrame = files
                .GroupBy(f => (f.Symbol, f.Id))
                .Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
            var shared = sharing.SelectMany(g => g).Select(f => (f.Symbol, f.Id)).ToHashSet();
            foreach (var symbol in build.Symbols)
            {
                if (!build.Names.TryGetName(symbol.NameHash, out string name))
                    continue;
                foreach (var frame in symbol.Frames)
                {
                    var key = (name, (int)frame.FrameNumber);
                    if (!byFrame.TryGetValue(key, out var source))
                        continue;
                    if (shared.Contains(key))
                    {
                        skipped++;
                        continue;
                    }
                    var png = DecodeOrNull(Path.Combine(dir, source.Name));
                    if (png is null)
                    {
                        unreadable++;
                        continue;
                    }
                    var got = BuildFrameImage.Extract(build, frame, pages, 1f);
                    if ((got.Width, got.Height) != (png.Value.Width, png.Value.Height))
                    {
                        mismatched++;
                        continue;
                    }
                    byte[] expected = Premultiplied(png.Value);
                    for (int i = 0; i < expected.Length; i++)
                        maxDiff = Math.Max(maxDiff, Math.Abs(got.Premultiplied[i] - expected[i]));
                    compared++;
                }
            }
        }
        return new Row(
            project,
            run.ExitCode,
            refusal,
            animations,
            frames,
            dotDot,
            sharing.Count,
            unnamed,
            bones,
            compared,
            mismatched,
            skipped,
            unreadable,
            maxDiff,
            seconds
        );
    }

    private static PixelBuffer? DecodeOrNull(string path)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            var png = Png.Decode(File.ReadAllBytes(path));
            return png.Channels == 4 && png.Depth == BitDepth.Eight ? png : null;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    private static byte[] Premultiplied(PixelBuffer png)
    {
        byte[] rgba = new byte[png.Width * png.Height * 4];
        for (int y = 0; y < png.Height; y++)
            Buffer.BlockCopy(png.Data, y * png.Stride, rgba, y * png.Width * 4, png.Width * 4);
        KtexPixels.Premultiply(rgba);
        return rgba;
    }

    private static string SymbolName(XElement folder)
    {
        string name = (string?)folder.Attribute("name") ?? "";
        if (name.Length == 0)
            return "symbol" + ((int?)folder.Attribute("id") ?? 0).ToString(CultureInfo.InvariantCulture);
        return name[0] == '/' ? name[1..] : name;
    }

    private static string BaseName(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.LastIndexOf('.');
        return dot >= 0 ? name[..dot] : name;
    }

    private static IEnumerable<string> Outermost(IEnumerable<string> dirs)
    {
        var distinct = dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return distinct.Where(d =>
            !distinct.Any(o =>
                !string.Equals(o, d, StringComparison.OrdinalIgnoreCase)
                && d.StartsWith(
                    o.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
            )
        );
    }
}
