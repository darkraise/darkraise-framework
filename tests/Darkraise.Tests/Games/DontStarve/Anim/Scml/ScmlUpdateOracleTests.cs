namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;

// The framework half of acceptance A13: scml.exe itself judges the updated project. The project is the exporter's own
// output, so its images are the baseline's files written as solid blue PNGs.
public class ScmlUpdateOracleTests
{
    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            File.Copy(file, target);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file));
        }
    }

    private static Dictionary<uint, FramePixels> ReadFrames(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var build = BuildBinary.Read(DstCorpus.ReadAll(archive.GetEntry("build.bin")!));
        var ktex = build.AtlasNames.Select(n => KtexFile.Parse(DstCorpus.ReadAll(archive.GetEntry(n)!))).ToList();
        var sizes = ktex.Select(k => ((int Width, int Height)?)(k.Mips[0].Width, k.Mips[0].Height)).ToList();
        float scale = BuildTextureScale.Measure(build, sizes).Scale;
        var pages = ktex.Select(BuildPagePixels.FromKtex).ToList();
        return build
            .Symbols.Single()
            .Frames.ToDictionary(f => f.FrameNumber, f => BuildFrameImage.Extract(build, f, pages, scale));
    }

    private static int MaxChannelDifference(FramePixels a, FramePixels b) =>
        a.Width == b.Width && a.Height == b.Height
            ? Enumerable.Range(0, a.Premultiplied.Length).Max(i => Math.Abs(a.Premultiplied[i] - b.Premultiplied[i]))
            : int.MaxValue;

    // Every pixel is opaque and the named channel is far above the other two.
    private static bool Dominant(FramePixels frame, int channel) =>
        Enumerable
            .Range(0, frame.Width * frame.Height)
            .All(i =>
            {
                int o = i * 4;
                int[] c = [frame.Premultiplied[o], frame.Premultiplied[o + 1], frame.Premultiplied[o + 2]];
                return c[channel] >= 200
                    && c.Where((_, k) => k != channel).All(v => v <= 55)
                    && frame.Premultiplied[o + 3] >= 250;
            });

    private static byte[]? ReadIfPresent(string folder, string relative)
    {
        string path = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    [Fact]
    [Trait("Category", "Corpus")]
    public void UpdatedProject_IsUpToDateForScmlExe_AndAForcedRecompileShowsTheReplacedFrame()
    {
        ScmlOracle.RequireCompiler();
        string root = DstCorpus.TempDir("scml-update-oracle");
        try
        {
            string compiler = ScmlOracle.CopyCompiler(root);
            var baseline = ScmlUpdateTests.Baseline();
            string mod = Path.Combine(root, "mod");
            string projectDir = Path.Combine(mod, "exported", "rig");
            string scml = Path.Combine(projectDir, "rig.scml");
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(mod).FullName, "modinfo.lua"), "name = \"rig\"\n");
            Directory.CreateDirectory(projectDir);
            using (var output = File.Create(scml))
                ScmlWriter.Write(output, baseline.Project);
            var files = baseline.Project.Folders.SelectMany(f => f.Files).ToList();
            foreach (var image in baseline.Images)
            {
                var file = files.Single(f => f.Name == image.RelativePath);
                string path = Path.Combine(projectDir, image.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(
                    path,
                    ScmlUpdateTests.PngOf(file.Width, file.Height, ScmlUpdateTests.Solid(file.Width, file.Height, 0, 0, 255))
                );
            }

            var first = ScmlOracle.Compile(compiler, scml, mod, force: true, ignoreSelfDate: false);
            Assert.True(first is { ExitCode: 0, ZipPath: not null }, first.Output);
            string zip = first.ZipPath!;
            var untouched = ScmlOracle.Compile(compiler, scml, mod, force: false, ignoreSelfDate: true);
            Assert.Contains("is up to date.", untouched.Output);

            var kleiFrames = ReadFrames(zip);
            var armFiles = baseline.Project.Folders.Single(f => f.Name == "arm").Files;
            int width = armFiles[0].Width,
                height = armFiles[0].Height;
            var blue = ScmlUpdateTests.Frame(width, height, ScmlUpdateTests.Solid(width, height, 0, 0, 255));
            var red = ScmlUpdateTests.Frame(width, height, ScmlUpdateTests.Solid(width, height, 255, 0, 0));
            // Klei's DXT frame against the artist's PNG: the measured difference is the bound the plan must accept.
            int bound = MaxChannelDifference(kleiFrames[0], blue);
            Assert.True(bound < 64, $"Klei's frame 0 differs from its source PNG by {bound}");

            Assert.Equal(width, kleiFrames[1].Width);
            ScmlProject oldProject;
            using (var input = File.OpenRead(scml))
                oldProject = ScmlReader.Read(input, "rig.scml");
            var plan = ScmlUpdate.Plan(
                oldProject,
                rel => ReadIfPresent(projectDir, rel),
                baseline,
                image => image.FrameNumber == 1 ? red : kleiFrames[image.FrameNumber],
                bound
            );
            Assert.Equal(1, plan.FreshNames);
            var written = Assert.Single(plan.ImagesToWrite);
            Assert.Equal("arm/arm-1.2.png", written.RelativePath);
            var armPlanned = plan.Project.Folders.Single(f => f.Name == "arm").Files;
            Assert.Equal("arm/arm-0.png", armPlanned[0].Name);
            Assert.Equal("arm/arm-1.2.png", armPlanned[1].Name);

            // What the app's Update does: write the project and the fresh image, then date the zip after both.
            DateTime stamp = File.GetLastWriteTimeUtc(zip).AddSeconds(5);
            using (var output = File.Create(scml))
                ScmlWriter.Write(output, plan.Project);
            string newPng = Path.Combine(projectDir, written.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            byte[] straight = BuildAlpha.ToStraight(red.Premultiplied);
            File.WriteAllBytes(newPng, ScmlUpdateTests.PngOf(width, height, straight));
            File.SetLastWriteTimeUtc(scml, stamp);
            File.SetLastWriteTimeUtc(newPng, stamp);

            string staleRoot = Path.Combine(root, "stale");
            CopyTree(mod, staleRoot);
            File.SetLastWriteTimeUtc(zip, stamp.AddSeconds(2));
            string freshRoot = Path.Combine(root, "fresh");
            CopyTree(mod, freshRoot);

            var stale = ScmlOracle.Compile(
                compiler,
                Path.Combine(staleRoot, "exported", "rig", "rig.scml"),
                staleRoot,
                force: false,
                ignoreSelfDate: true
            );
            Assert.DoesNotContain("is up to date.", stale.Output);

            string freshScml = Path.Combine(freshRoot, "exported", "rig", "rig.scml");
            string freshZip = Path.Combine(freshRoot, "anim", "rig.zip");
            byte[] zipBefore = File.ReadAllBytes(freshZip);
            var current = ScmlOracle.Compile(compiler, freshScml, freshRoot, force: false, ignoreSelfDate: true);
            Assert.Contains("is up to date.", current.Output);
            Assert.Equal(zipBefore, File.ReadAllBytes(freshZip));
            // scml.exe -f skips only its own up-to-date test; export.py rebuilds the zip only when the intermediate zip
            // is strictly newer than anim/<stem>.zip.
            File.SetLastWriteTimeUtc(freshZip, File.GetLastWriteTimeUtc(zip).AddSeconds(-10));

            var forced = ScmlOracle.Compile(compiler, freshScml, freshRoot, force: true, ignoreSelfDate: true);
            Assert.Equal(0, forced.ExitCode);
            var recompiled = ReadFrames(freshZip);
            Assert.True(Dominant(recompiled[1], 0), "the replaced frame did not come back red");
            Assert.True(Dominant(recompiled[0], 2), "the kept frame did not stay blue");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
