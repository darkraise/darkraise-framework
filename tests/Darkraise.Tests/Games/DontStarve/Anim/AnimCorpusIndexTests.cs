namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;

public sealed class AnimCorpusIndexTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(),
        "dst-formats-tests",
        "index-" + Guid.NewGuid().ToString("N")[..8]
    );

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    private static void Zip(string path, params (string Name, byte[] Data)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
            using (var s = zip.CreateEntry(name).Open())
                s.Write(data);
    }

    private (string Mod, string Data) Corpus()
    {
        string mod = Path.Combine(root, "mod"),
            data = Path.Combine(root, "data");
        Zip(
            Path.Combine(mod, "anim", "a.zip"),
            ("anim.bin", AnimBinary.Write(AnimBinaryTests.Sample())),
            ("build.bin", BuildBinary.Write(BuildBinaryTests.Sample()))
        );
        Zip(Path.Combine(data, "anim", "b.zip"), ("build.bin", BuildBinary.Write(BuildBinaryTests.Sample())));
        File.WriteAllBytes(Path.Combine(data, "anim", "bad.zip"), [1, 2, 3]);
        Directory.CreateDirectory(Path.Combine(data, "anim", "dynamic"));
        File.WriteAllBytes(Path.Combine(data, "anim", "dynamic", "skin1.dyn"), [9, 9]);
        var skin = BuildBinaryTests.Sample();
        skin.Name = "skin1";
        using var inner = new MemoryStream();
        using (var z = new ZipArchive(inner, ZipArchiveMode.Create, leaveOpen: true))
        using (var s = z.CreateEntry("build.bin").Open())
            s.Write(BuildBinary.Write(skin));
        Zip(Path.Combine(data, "databundles", "anim_dynamic.zip"), ("anim/dynamic/skin1.zip", inner.ToArray()));
        return (mod, data);
    }

    [Fact]
    public void Scan_AnswersBanksBuildsNamesAndDyns()
    {
        var (mod, data) = Corpus();
        var index = AnimCorpusIndex.Scan([mod], data, null, default);
        Assert.Contains(index.ZipsForBank(KleiHash.Of("wilson")), s => s.Path.EndsWith("a.zip", StringComparison.Ordinal));
        Assert.Equal(["a.zip", "b.zip"], index.ZipsForBuild("WILSON").Select(s => Path.GetFileName(s.Path)));
        Assert.Equal("arm", index.NameOf(KleiHash.Of("arm")));
        var skin = Assert.Single(index.ZipsForBuild("skin1"));
        Assert.EndsWith("skin1.dyn", index.DynFor(skin), StringComparison.Ordinal);
        Assert.Contains(index.Failures, f => f.Source.Path.EndsWith("bad.zip", StringComparison.Ordinal));
    }

    [Fact]
    public void OpenLooseZip_LetsASaveReplaceTheZipWhileTheScanHoldsIt()
    {
        string path = Path.Combine(root, "mod", "anim", "a.zip");
        Zip(path, ("anim.bin", AnimBinary.Write(AnimBinaryTests.Sample())));
        byte[] saved = [1, 2, 3];
        File.WriteAllBytes(path + ".tmp", saved);

        using (AnimCorpusIndex.OpenLooseZip(path))
            File.Replace(path + ".tmp", path, path + ".bak");

        Assert.Equal(saved, File.ReadAllBytes(path));
    }

    [Fact]
    public void Scan_RecordsAnOversizeEntryAsThatZipsFailure_AndKeepsScanning()
    {
        var (mod, data) = Corpus();
        Zip(Path.Combine(mod, "anim", "huge.zip"), ("anim.bin", new byte[AnimCorpusIndex.MaxEntryBytes + 1]));
        var index = AnimCorpusIndex.Scan([mod], data, null, default);
        var failure = Assert.Single(index.Failures, f => f.Source.Path.EndsWith("huge.zip", StringComparison.Ordinal));
        Assert.Contains("larger than the index reads", failure.Error, StringComparison.Ordinal);
        Assert.Contains(index.ZipsForBank(KleiHash.Of("wilson")), s => s.Path.EndsWith("a.zip", StringComparison.Ordinal));
    }

    [Fact]
    public void Update_RescansOnlyChangedZips_AndSnapshotsRoundTrip()
    {
        var (mod, data) = Corpus();
        var index = AnimCorpusIndex.Scan([mod], data, null, default);
        File.SetLastWriteTimeUtc(Path.Combine(mod, "anim", "a.zip"), DateTime.UtcNow.AddMinutes(1));
        var updated = index.Update([mod], data, default);
        Assert.Equal(1, updated.Rescanned);
        using var ms = new MemoryStream();
        updated.Write(ms);
        ms.Position = 0;
        var read = AnimCorpusIndex.Read(ms);
        Assert.NotNull(read);
        Assert.Equal(updated.ZipsForBuild("wilson"), read.ZipsForBuild("wilson"));
        Assert.Equal("arm", read.NameOf(KleiHash.Of("arm")));
        Assert.Equal(updated.Sources, read.Sources);
        Assert.Equal(updated.Failures, read.Failures);
        Assert.Equal(updated.ZipsForBank(KleiHash.Of("wilson")), read.ZipsForBank(KleiHash.Of("wilson")));
        var skin = Assert.Single(updated.ZipsForBuild("skin1"));
        Assert.Equal(updated.DynFor(skin), read.DynFor(skin));
        Assert.Null(AnimCorpusIndex.Read(new MemoryStream([1, 2, 3, 4, 5])));
    }

    [Fact]
    public void Entries_list_banks_build_and_animation_names_per_zip_and_survive_a_snapshot()
    {
        var (mod, data) = Corpus();
        var index = AnimCorpusIndex.Scan([mod], data, null, default);
        var a = index.Entries.Single(e => Path.GetFileName(e.Source.Path) == "a.zip");
        Assert.NotEmpty(a.Banks);
        Assert.Equal(AnimBinaryTests.Sample().Animations.Select(x => x.Name).Distinct(), a.Animations);
        Assert.Equal(BuildBinaryTests.Sample().Name, a.Build);
        Assert.Contains(BuildBinaryTests.Sample().Name, index.BuildNames);
        using var ms = new MemoryStream();
        index.Write(ms);
        ms.Position = 0;
        var read = AnimCorpusIndex.Read(ms)!;
        Assert.Equal(a.Animations, read.Entries.Single(e => Path.GetFileName(e.Source.Path) == "a.zip").Animations);
    }

    [Fact]
    public void A_version_1_snapshot_reads_as_null()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(0x58494144u);
            w.Write(1);
        }
        ms.Position = 0;
        Assert.Null(AnimCorpusIndex.Read(ms));
    }

    [Fact]
    public void A_root_listed_but_missing_mid_scan_and_a_locked_folder_do_not_fail_the_scan()
    {
        var (mod, data) = Corpus();
        string locked = Path.Combine(mod, "locked");
        Directory.CreateDirectory(locked);
        SetListing(locked, allowed: false);
        try
        {
            // root lists a mode-000 folder, and an administrator can list past an ACL deny (a hosted Windows runner).
            bool lockHolds = ListingIsRefused(locked);
            var index = AnimCorpusIndex.Scan([mod, Path.Combine(root, "gone")], data, null, default);
            Assert.NotEmpty(index.Sources);
            if (!lockHolds)
                Assert.Skip("this process can list the locked folder, so only the missing-root half ran");
        }
        finally
        {
            SetListing(locked, allowed: true);
        }
    }

    private static bool ListingIsRefused(string path)
    {
        try
        {
            Directory.GetFileSystemEntries(path);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    // An ACL deny on Windows, mode 000 elsewhere.
    private static void SetListing(string path, bool allowed)
    {
        if (OperatingSystem.IsWindows())
        {
            var info = new DirectoryInfo(path);
            var acl = info.GetAccessControl();
            var deny = new System.Security.AccessControl.FileSystemAccessRule(
                System.Security.Principal.WindowsIdentity.GetCurrent().User!,
                System.Security.AccessControl.FileSystemRights.ListDirectory,
                System.Security.AccessControl.AccessControlType.Deny
            );
            if (allowed)
                acl.RemoveAccessRule(deny);
            else
                acl.AddAccessRule(deny);
            info.SetAccessControl(acl);
        }
        else
        {
            File.SetUnixFileMode(
                path,
                allowed ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.None
            );
        }
    }
}
