namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

public class KraneOracleTests
{
    [Fact]
    public void Krane_ReadsAnAppWrittenBuildZip()
    {
        string krane = KraneOracle.RequireKrane();
        string dir = DstCorpus.TempDir("krane");
        var images = new Dictionary<string, PackImage>
        {
            ["arm-0"] = new("arm-0", 24, 16, Opaque(24, 16)),
            ["arm-1"] = new("arm-1", 20, 20, Opaque(20, 20)),
            ["head-0"] = new("head-0", 40, 36, Opaque(40, 36)),
        };
        var packed = KleiAtlasPacker.Pack([.. images.Values]);
        var pageNames = packed.Pages.Select((_, i) => $"atlas-{i}.tex").ToList();
        var build = BuildFile.Compose("kranetest", [new("arm", [new ComposeFrame(0, 1, 0, 0, "arm-0"), new ComposeFrame(1, 1, 0, 0, "arm-1")]), new("head", [new ComposeFrame(0, 1, 0, -30, "head-0")])], images, packed, pageNames);
        var anim = new AnimFile();
        var a = new Animation { Name = "idle", Facing = AnimFacing.Right, BankHash = anim.Names.Add("kranetest"), FrameRate = 30 };
        var frame = new AnimFrame { X = -20, Y = -50, Width = 40, Height = 60 };
        frame.Elements.Add(new AnimElement(anim.Names.Add("head"), 0, anim.Names.Add("head"), 1, 0, 0, 1, 0, 0, 0));
        frame.Elements.Add(new AnimElement(anim.Names.Add("arm"), 1, anim.Names.Add("arm"), 1, 0, 0, 1, 10, 0, 0.1f));
        a.Frames.Add(frame);
        anim.Animations.Add(a);
        string zipPath = Path.Combine(dir, "kranetest.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            Put(zip, "anim.bin", AnimBinary.Write(anim));
            Put(zip, "build.bin", BuildBinary.Write(build));
            for (int i = 0; i < packed.Pages.Count; i++)
                Put(zip, pageNames[i], KleiAtlasPacker.ToKtex(packed.Pages[i]).ToBytes());
        }
        string outDir = Path.Combine(dir, "out");
        var (exit, log) = KraneOracle.Run(krane, zipPath, outDir);
        Assert.True(exit == 0, $"krane exit {exit}: {log}");
        Assert.Equal(3, Directory.EnumerateFiles(outDir, "*.png", SearchOption.AllDirectories).Count());
    }

    [Fact]
    public void NoProcessIsStartedOutsideTheKraneOracle()
    {
        string repo = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(repo, "src", "Darkraise")))
            repo = Path.GetDirectoryName(repo) ?? throw new InvalidOperationException("repository root not found");
        var scanned = new[] { Path.Combine(repo, "src", "Darkraise", "Games", "DontStarve"), Path.Combine(repo, "src", "Darkraise", "Imaging"), Path.Combine(repo, "tests", "Darkraise.Tests", "Games", "DontStarve") };
        string[] oracles = ["KraneOracle.cs", "KraneOracleTests.cs", "ScmlOracle.cs"];
        var users = scanned.SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(f => File.ReadAllText(f) is var t && (t.Contains("Process.Start", StringComparison.Ordinal) || t.Contains("ProcessStartInfo", StringComparison.Ordinal)))
            .ToList();
        var offenders = users.Where(f => !oracles.Contains(Path.GetFileName(f))).ToList();
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
        Assert.Contains(users, f => Path.GetFileName(f) == "ScmlOracle.cs");
    }

    private static byte[] Opaque(int w, int h) => Enumerable.Range(0, w * h).SelectMany(i => new byte[] { (byte)(i % 251), 80, 160, 255 }).ToArray();

    private static void Put(ZipArchive zip, string name, byte[] data)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(data);
    }
}
