using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.Readers;
using Darkraise.Games.SpaceRanger.ServiceModels;
using Darkraise.Games.SpaceRanger.Services;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ModComparatorTests
{
    private static readonly TextFileReader Reader = new();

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
}
