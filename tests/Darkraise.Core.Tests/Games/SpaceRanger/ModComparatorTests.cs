using System.Text;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.Readers;
using Darkraise.Games.SpaceRanger.ServiceModels;
using Darkraise.Games.SpaceRanger.Services;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ModComparatorTests : IDisposable
{
    private static readonly TextFileReader Reader = new();

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"sr_comparator_{Guid.NewGuid():N}");
    private readonly ModScanner _scanner = new();

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private static Darkraise.Games.SpaceRanger.Models.DatFile Dat(string text) => Reader.FromText(text, SupportedFormats.HDMain);

    [Fact]
    public async Task CompareDatFile_ClassifiesAddedRemovedAndModified()
    {
        var oldFile = Dat("Shared=old\nOnlyOld=1\nSame=x");
        var newFile = Dat("Shared=new\nOnlyNew=2\nSame=x");

        var items = await new ModComparator(null!).CompareDatFileAsync(newFile, oldFile, getChangeDetails: true);

        Assert.NotNull(items);
        var byKey = items!.ToDictionary(i => i.Key, i => i);

        // Both sides define Shared with different values: the collision case Overlap mode reports.
        Assert.Equal(DiffType.Modified, byKey["Shared"].DiffType);
        Assert.Equal("old", byKey["Shared"].OldValue);
        Assert.Equal("new", byKey["Shared"].NewValue);

        Assert.Equal(DiffType.Removed, byKey["OnlyOld"].DiffType);
        Assert.Equal(DiffType.Added, byKey["OnlyNew"].DiffType);

        // A key both sides define identically is not a difference at all.
        Assert.DoesNotContain(items, i => i.Key == "Same");
    }

    [Fact]
    public async Task CompareDatFile_LargeIdenticalKeySet_CompletesQuickly()
    {
        // Two near-identical copies of one mod: the intersection is every key, which is exactly
        // where a per-key linear scan over the old side degrades to O(N^2).
        var keys = Enumerable.Range(0, 4000);
        var oldFile = Dat(string.Join("\n", keys.Select(i => $"Key{i}=v{i}")));
        var newFile = Dat(string.Join("\n", keys.Select(i => $"Key{i}=v{i}" + (i == 3999 ? "changed" : ""))));

        var started = System.Diagnostics.Stopwatch.StartNew();
        var items = await new ModComparator(null!).CompareDatFileAsync(newFile, oldFile, getChangeDetails: true);
        started.Stop();

        Assert.NotNull(items);
        Assert.Single(items!);
        Assert.Equal("Key3999", items![0].Key);
        Assert.True(
            started.ElapsedMilliseconds < 2000,
            $"took {started.ElapsedMilliseconds}ms — the per-key lookup is still linear"
        );
    }

    [Fact]
    public void CompareModuleInfo_UnderAnotherCulture_WritesNoNormalResourcesInvariantly()
    {
        FileDiff? diff = null;

        TestCulture.RunUnderGerman(() =>
            diff = new ModComparator(null!).CompareModuleInfo(
                new ModuleInfo("ModuleInfo.txt") { NoNormalResources = -1 },
                new ModuleInfo("ModuleInfo.txt") { NoNormalResources = -2 }
            )
        );

        var item = Assert.Single(diff!.DiffItems, i => i.Key == ModuleInfo.KeyNoNormalResources);
        Assert.Equal("-1", item.NewValue);
        Assert.Equal("-2", item.OldValue);
    }

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
            bytes[i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static byte[] UnloadableDat(byte last = 0x0C) =>
        [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, last];

    private string CreateMod(string side)
    {
        var modDir = Path.Combine(_tempDir, side, "Mod");
        Directory.CreateDirectory(modDir);
        File.WriteAllText(Path.Combine(modDir, "ModuleInfo.txt"), "Name=Mod\nAuthor=Dev", Encoding.UTF8);
        return modDir;
    }

    private async Task<(Mod New, Mod Old)> ScanAsync(
        string newModDir,
        string oldModDir,
        string scannedFile,
        ModFileType? scannedAs = null
    )
    {
        var newMod = (await _scanner.PopulateModDetailsAsync(newModDir, scanModFiles: true)).Data!;
        var oldMod = (await _scanner.PopulateModDetailsAsync(oldModDir, scanModFiles: true)).Data!;
        Assert.Contains(newMod.Files, f => f.RelativePath == scannedFile && (scannedAs is null || f.FileType == scannedAs));
        Assert.Contains(oldMod.Files, f => f.RelativePath == scannedFile && (scannedAs is null || f.FileType == scannedAs));
        return (newMod, oldMod);
    }

    private async Task<ModDiff?> CompareAsync(
        string newModDir,
        string oldModDir,
        string scannedFile,
        ModFileType? scannedAs = null
    )
    {
        var (newMod, oldMod) = await ScanAsync(newModDir, oldModDir, scannedFile, scannedAs);
        return await new ModComparator(_scanner).CompareModsAsync(newMod, oldMod, []);
    }

    private static FileDiff? DiffFor(ModDiff? diff, string relativePath) =>
        diff?.FileDiffs.SingleOrDefault(f => f.FileName == relativePath);

    // The scanner types a .pkg as Misc; only a caller that typed it Pkg reaches the comparator's Pkg arm.
    private async Task<ModDiff?> ComparePkgAsync(string newModDir, string oldModDir, bool typed)
    {
        var (newMod, oldMod) = await ScanAsync(newModDir, oldModDir, "data.pkg");
        if (typed)
        {
            TypeAsPkg(newMod);
            TypeAsPkg(oldMod);
        }
        return await new ModComparator(_scanner).CompareModsAsync(newMod, oldMod, []);
    }

    private static void TypeAsPkg(Mod mod) =>
        mod.Files = [.. mod.Files.Select(f => f.RelativePath == "data.pkg" ? new ModFile(ModFileType.Pkg, mod, "data.pkg") : f)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompareMods_reports_a_pkg_with_one_changed_byte(bool typed)
    {
        var newDir = CreateMod("new");
        var oldDir = CreateMod("old");
        var changed = Pattern(4096);
        changed[2000] ^= 0xFF;
        File.WriteAllBytes(Path.Combine(newDir, "data.pkg"), changed);
        File.WriteAllBytes(Path.Combine(oldDir, "data.pkg"), Pattern(4096));

        var result = await ComparePkgAsync(newDir, oldDir, typed);

        var diff = DiffFor(result, "data.pkg");
        Assert.NotNull(diff);
        Assert.Equal(DiffType.Modified, diff!.DiffType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompareMods_reports_no_diff_for_equal_pkgs(bool typed)
    {
        var newDir = CreateMod("new");
        var oldDir = CreateMod("old");
        File.WriteAllBytes(Path.Combine(newDir, "data.pkg"), Pattern(4096));
        File.WriteAllBytes(Path.Combine(oldDir, "data.pkg"), Pattern(4096));

        Assert.Null(await ComparePkgAsync(newDir, oldDir, typed));

        File.WriteAllBytes(Path.Combine(newDir, "other.bin"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(oldDir, "other.bin"), [1, 2, 4]);

        var result = await ComparePkgAsync(newDir, oldDir, typed);

        Assert.NotNull(result);
        Assert.NotNull(DiffFor(result, "other.bin"));
        Assert.Null(DiffFor(result, "data.pkg"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompareMods_reports_a_pkg_of_another_length(bool typed)
    {
        var newDir = CreateMod("new");
        var oldDir = CreateMod("old");
        File.WriteAllBytes(Path.Combine(newDir, "data.pkg"), Pattern(4097));
        File.WriteAllBytes(Path.Combine(oldDir, "data.pkg"), Pattern(4096));

        var result = await ComparePkgAsync(newDir, oldDir, typed);

        var diff = DiffFor(result, "data.pkg");
        Assert.NotNull(diff);
        Assert.Equal(DiffType.Modified, diff!.DiffType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompareMods_reports_an_unloadable_dat_that_differs(bool newSideLoads)
    {
        var newDir = CreateMod("new");
        var oldDir = CreateMod("old");
        var newPath = Path.Combine(newDir, "main.dat");
        var oldPath = Path.Combine(oldDir, "main.dat");
        if (newSideLoads)
            Dat("Key=value").SaveToDatFile(newPath);
        else
            File.WriteAllBytes(newPath, UnloadableDat(0x0D));
        File.WriteAllBytes(oldPath, UnloadableDat());
        Assert.Equal(newSideLoads, DatFileLoader.FromDatFile(newPath) is not null);
        Assert.Null(DatFileLoader.FromDatFile(oldPath));

        var diff = DiffFor(await CompareAsync(newDir, oldDir, "main.dat", ModFileType.MainDat), "main.dat");

        Assert.NotNull(diff);
        Assert.Equal(DiffType.Modified, diff!.DiffType);
        Assert.Equal(ModFileType.MainDat, diff.FileType);
    }

    [Fact]
    public async Task CompareMods_reports_no_diff_for_equal_unloadable_dats()
    {
        var newDir = CreateMod("new");
        var oldDir = CreateMod("old");
        File.WriteAllBytes(Path.Combine(newDir, "main.dat"), UnloadableDat());
        File.WriteAllBytes(Path.Combine(oldDir, "main.dat"), UnloadableDat());
        Assert.Null(DatFileLoader.FromDatFile(Path.Combine(newDir, "main.dat")));

        Assert.Null(DiffFor(await CompareAsync(newDir, oldDir, "main.dat", ModFileType.MainDat), "main.dat"));
    }
}
