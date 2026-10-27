namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Anim;

[Trait("Category", "Corpus")]
public class DstAnimCorpusRoundTripTests(ITestOutputHelper output)
{
    private sealed class Tally
    {
        public int Anim,
            AnimSame,
            Build,
            BuildSame,
            Hashless;
        public readonly StringBuilder Report = new();

        // Spec A11 rejects invalid UTF-8; these workshop files store GBK text where a UTF-8 animation name belongs.
        private static readonly Dictionary<string, string> Excluded = new()
        {
            [Path.Combine("1951468597", "anim", "hua_house_sale.zip")] = "animation name is GBK text, not UTF-8",
            [Path.Combine("1951468597", "anim", "hua_window.zip")] = "animation name is GBK text, not UTF-8",
            [Path.Combine("1951468597", "anim", "hua_window_punk.zip")] = "animation name is GBK text, not UTF-8",
        };

        public void Check(string where, string entry, byte[] data, Func<byte[], byte[]> roundTrip, bool isBuild)
        {
            if (isBuild)
                Build++;
            else
                Anim++;
            try
            {
                byte[] again = roundTrip(data);
                int diff = Enumerable
                    .Range(0, Math.Min(data.Length, again.Length))
                    .FirstOrDefault(
                        i => data[i] != again[i],
                        again.Length == data.Length ? -1 : Math.Min(data.Length, again.Length)
                    );
                if (diff < 0)
                {
                    if (isBuild)
                        BuildSame++;
                    else
                        AnimSame++;
                }
                else
                    Report.AppendLine(CultureInfo.InvariantCulture, $"{where}!{entry}: first difference at byte {diff}");
                if (isBuild && !BuildBinary.Read(data).Names.Present)
                    Hashless++;
            }
            catch (DstFormatException ex)
            {
                var reason = Excluded.FirstOrDefault(e => where.EndsWith(e.Key, StringComparison.OrdinalIgnoreCase));
                if (reason.Key is not null && ex.Reason.Contains("not valid UTF-8", StringComparison.Ordinal))
                {
                    if (isBuild)
                        Build--;
                    else
                        Anim--;
                    Report.AppendLine(CultureInfo.InvariantCulture, $"{where}!{entry}: excluded — {reason.Value}");
                }
                else
                    Report.AppendLine(CultureInfo.InvariantCulture, $"{where}!{entry}: {ex.Message}");
            }
        }

        public void Visit(string where, ZipArchive zip)
        {
            if (zip.GetEntry("anim.bin") is { } a)
                Check(where, "anim.bin", DstCorpus.ReadAll(a), d => AnimBinary.Write(AnimBinary.Read(d)), false);
            if (zip.GetEntry("build.bin") is { } b)
                Check(where, "build.bin", DstCorpus.ReadAll(b), d => BuildBinary.Write(BuildBinary.Read(d)), true);
        }
    }

    private void Verdict(string name, Tally t, int animFloor, int buildFloor, int hashlessFloor = 0)
    {
        string head =
            $"{name}: anim {t.AnimSame}/{t.Anim} (floor {animFloor}), build {t.BuildSame}/{t.Build} (floor {buildFloor}), hashless {t.Hashless}";
        DstCorpus.WriteReport("roundtrip-" + name, head + Environment.NewLine + t.Report);
        output.WriteLine(head);
        Assert.True(t.AnimSame == t.Anim && t.BuildSame == t.Build, head + Environment.NewLine + t.Report);
        Assert.True(t.Anim >= animFloor && t.Build >= buildFloor && t.Hashless >= hashlessFloor, head);
    }

    [Fact]
    public void Vanilla_RoundTripsByteIdentical()
    {
        string install = DstCorpus.RequireInstall();
        var snap = DstCorpus.Snapshot(Path.Combine(install, "data", "anim"));
        var t = new Tally();
        foreach (var (path, zip, _) in DstCorpus.Zips(Path.Combine(install, "data", "anim")))
            if (zip is not null)
                t.Visit(path, zip);
        Verdict("vanilla", t, 2803, 3049);
        snap.AssertUnchanged();
    }

    [Fact]
    public void DynamicBundle_RoundTripsByteIdentical()
    {
        string install = DstCorpus.RequireInstall();
        string bundle = Path.Combine(install, "data", "databundles", "anim_dynamic.zip");
        var snap = DstCorpus.Snapshot(Path.Combine(install, "data", "databundles"));
        var t = new Tally();
        using (var outer = ZipFile.OpenRead(bundle))
            foreach (var entry in outer.Entries.Where(e => e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                using var inner = new ZipArchive(new MemoryStream(DstCorpus.ReadAll(entry)), ZipArchiveMode.Read);
                t.Visit(bundle + "!" + entry.FullName, inner);
            }
        Verdict("bundle", t, 60, 3430);
        snap.AssertUnchanged();
    }

    [Fact]
    public void ModsAndWorkshop_RoundTripByteIdentical()
    {
        string install = DstCorpus.RequireInstall();
        string mods = Path.Combine(install, "mods");
        string? workshop = DstCorpus.Workshop(install);
        var snap = DstCorpus.Snapshot(mods, workshop);
        var t = new Tally();
        var unopenable = new List<string>();
        foreach (var (path, zip, error) in DstCorpus.Zips(mods, workshop))
            if (zip is not null)
                t.Visit(path, zip);
            else
                unopenable.Add($"{path}: {error}");
        t.Report.AppendLine(CultureInfo.InvariantCulture, $"unopenable zips (not anim files, reported only): {unopenable.Count}")
            .AppendLine(string.Join(Environment.NewLine, unopenable));
        Verdict("mods", t, 942, 1038, hashlessFloor: 20);
        snap.AssertUnchanged();
    }
}
