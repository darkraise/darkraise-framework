namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.IO.Compression;
using System.Xml.Linq;
using Darkraise.Games.DontStarve.Anim;

[Trait("Category", "Corpus")]
public class ScmlOracleTests
{
    private static string Sapling()
    {
        string? path = ScmlCorpus.Projects().FirstOrDefault(p => Path.GetFileName(p) == "sapling.scml");
        if (path is null && Environment.GetEnvironmentVariable("DARKRAISE_REQUIRE_CORPUS") == "1")
            Assert.Fail("no-corpus: sapling.scml is not in the SCML corpus");
        if (path is null)
            Assert.Skip("no-corpus: sapling.scml is not in the SCML corpus");
        return path!;
    }

    private static string Compiler() => ScmlOracle.CopyCompiler(Path.Combine(Path.GetTempPath(), "dst-formats-tests"));

    [Fact]
    public void Compile_Sapling_WritesTheZipWith17AnimationsAt40Fps_AndTouchesNothingInTheSources()
    {
        string source = Sapling();
        string compiler = Compiler();
        var snapshot = DstCorpus.Snapshot(ScmlOracle.RequireCompiler(), Path.GetDirectoryName(source));
        string work = DstCorpus.TempDir("scml-oracle");
        string scml = ScmlCorpus.CopyProject(source, work);
        string modDir = Path.Combine(work, "mod");

        var run = ScmlOracle.Compile(compiler, scml, modDir, force: true, ignoreSelfDate: false);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Equal(Path.Combine(modDir, "anim", "sapling.zip"), run.ZipPath);
        using var zip = ZipFile.OpenRead(run.ZipPath!);
        var anim = AnimBinary.Read(DstCorpus.ReadAll(zip.GetEntry("anim.bin")!));
        Assert.Equal(17, anim.Animations.Count);
        Assert.All(anim.Animations, a => Assert.Equal(40f, a.FrameRate));
        snapshot.AssertUnchanged();
    }

    [Fact]
    public void Compile_RefusesAMissingImage_WithKleisMessageAndWritesNoZip()
    {
        string source = Sapling();
        string work = DstCorpus.TempDir("scml-oracle-missing");
        string scml = ScmlCorpus.CopyProject(source, work);
        string firstImage = (string)XDocument.Load(scml).Descendants("file").First().Attribute("name")!;
        File.Delete(Path.Combine(Path.GetDirectoryName(scml)!, firstImage));

        var run = ScmlOracle.Compile(Compiler(), scml, Path.Combine(work, "mod"), force: true, ignoreSelfDate: false);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Null(run.ZipPath);
        Assert.Contains($"ERROR: Missing image '{firstImage}' referenced by 'sapling.scml'.", run.Output);
    }

    [Fact]
    public void Compile_FlagSpellings_AreDashFForceAndDoubleDashIgnoreSelfDate()
    {
        string source = Sapling();
        string compiler = Compiler();
        string exe = Path.Combine(compiler, "scml.exe");
        string work = DstCorpus.TempDir("scml-oracle-flags");
        string scml = ScmlCorpus.CopyProject(source, work);
        string modDir = Path.Combine(work, "mod");
        Assert.Equal(0, ScmlOracle.Compile(compiler, scml, modDir, force: true, ignoreSelfDate: false).ExitCode);

        DateTime original = File.GetLastWriteTimeUtc(exe);
        try
        {
            // scml.exe rebuilds when its own executable is newer than the zip; the flag turns that test off.
            File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddDays(1));

            var plain = ScmlOracle.Compile(compiler, scml, modDir, force: false, ignoreSelfDate: false);
            Assert.Equal(0, plain.ExitCode);
            Assert.DoesNotContain("is up to date.", plain.Output);

            var ignoring = ScmlOracle.Compile(compiler, scml, modDir, force: false, ignoreSelfDate: true);
            Assert.Equal(0, ignoring.ExitCode);
            Assert.Contains("is up to date.", ignoring.Output);

            var forced = ScmlOracle.Compile(compiler, scml, modDir, force: true, ignoreSelfDate: true);
            Assert.Equal(0, forced.ExitCode);
            Assert.DoesNotContain("is up to date.", forced.Output);
        }
        finally
        {
            File.SetLastWriteTimeUtc(exe, original);
        }
    }
}
