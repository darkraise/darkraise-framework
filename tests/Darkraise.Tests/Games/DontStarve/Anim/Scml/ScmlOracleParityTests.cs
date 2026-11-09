namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Globalization;
using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Imaging.Formats;

[Trait("Category", "Corpus")]
public sealed class ScmlOracleParityTests(ITestOutputHelper output)
{
    [Fact]
    public void A1_A2_EveryCorpusProjectMatchesScmlExe()
    {
        var projects = ScmlCorpus.Projects();
        ScmlOracle.RequireCompiler();
        string temp = DstCorpus.TempDir("scml-parity");
        var report = new StringBuilder();
        int failures = 0;
        try
        {
            string compiler = ScmlOracle.CopyCompiler(temp);
            for (int i = 0; i < projects.Count; i++)
                failures += CheckOne(projects[i], i, temp, compiler, report);
        }
        finally
        {
            ScmlRuleCaseTests.TryDelete(temp);
        }
        DstCorpus.WriteReport("scml-oracle-parity", report.ToString());
        output.WriteLine(report.ToString());
        Assert.True(failures == 0, report.ToString());
    }

    private static int CheckOne(string source, int index, string temp, string compiler, StringBuilder report)
    {
        string name = Path.GetFileName(source);
        string copy = ScmlParity.CopiedScml(ScmlCorpus.CopyProject(source, temp), source);
        string modDir = Directory.CreateDirectory(Path.Combine(temp, $"out-{index}")).FullName;
        var run = ScmlOracle.Compile(compiler, copy, modDir, force: true, ignoreSelfDate: false);
        bool oracleRefused = run.ExitCode != 0 || run.ZipPath is null;

        ScmlProject? project = null;
        ScmlImportResult? ours = null;
        string? refusal = null;
        try
        {
            ours = ScmlParity.CompileFile(copy, out project);
        }
        catch (ScmlFormatException ex)
        {
            refusal = ex.Message;
        }

        if (oracleRefused || refusal is not null)
        {
            if (
                oracleRefused
                && refusal is not null
                && (
                    ScmlParity.SameCause(refusal, ScmlParity.OracleCause(run.Output))
                    || ScmlParity.IsNoAnimationRefusal(refusal, run.Output)
                )
            )
            {
                report.AppendLine(CultureInfo.InvariantCulture, $"{name}: both refuse: {refusal}");
                return 0;
            }
            report.AppendLine(
                CultureInfo.InvariantCulture,
                $"{name}: scml.exe {(oracleRefused ? "refused: " + ScmlParity.OracleCause(run.Output) : "accepted")}; ours {(refusal is null ? "accepted" : "refused: " + refusal)}"
            );
            return 1;
        }

        var klei = ScmlParity.ReadZip(run.ZipPath!);
        var unnamed = project!
            .Entities.SelectMany(e => e.Animations)
            .Where(a => a.Timelines.Any(t => string.IsNullOrEmpty(t.Name)))
            .Select(a => ScmlLayerNames.Facing(a.Name).Name)
            .ToHashSet();
        var diffs = ScmlParity.CompareAnim(ours!.Anim, klei.Anim, klei.Build, unnamed, out int boundsSkipped);
        diffs.AddRange(ScmlParity.CompareBuild(ours.Build, klei.Build));

        string dir = Path.GetDirectoryName(copy)!;
        var duplicates = ScmlParity.DuplicateBaseNames(project);
        int checkedFrames = 0,
            skippedFrames = 0;
        foreach (
            var (build, pages, label) in new[]
            {
                (ours.Build, ScmlParity.PageList(ours.Pages), "ours"),
                (klei.Build, ScmlParity.PageList(klei.Pages), "scml.exe"),
            }
        )
        foreach (var frame in build.Symbols.SelectMany(s => s.Frames.Select(f => (s.NameHash, Frame: f))))
        {
            var file = ScmlParity.FileOf(project, frame.NameHash, frame.Frame.FrameNumber);
            if (file is null || duplicates.Contains(ScmlParity.BaseName(file.Name)))
            {
                skippedFrames++;
                continue;
            }
            byte[] png = File.ReadAllBytes(Path.Combine(dir, file.Name.Replace('/', Path.DirectorySeparatorChar)));
            var decoded = PngImage.DecodeRgba8(png);
            if (decoded.Width != file.Width || decoded.Height != file.Height)
            {
                skippedFrames++;
                continue;
            }
            checkedFrames++;
            int diff = ScmlParity.MaxPixelDifference(build, pages, frame.Frame, png);
            if (diff > ScmlParity.PixelBound)
                diffs.Add($"{label} {file.Name}: pixel difference {diff} exceeds {ScmlParity.PixelBound}");
        }

        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"{name}: {(diffs.Count == 0 ? "match" : diffs.Count + " differences")}; {ours.Anim.Animations.Count} animations, bounds skipped on {boundsSkipped} frames, pixels checked on {checkedFrames} frames, skipped on {skippedFrames} (duplicate base name or size mismatch)"
        );
        foreach (string d in diffs.Take(10))
            report.AppendLine("    " + d);
        return diffs.Count == 0 ? 0 : 1;
    }
}
