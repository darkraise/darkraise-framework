using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.ServiceModels;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ServiceModelsTests
{
    // =========== 1. FileDiff ===========

    [Fact]
    public void FileDiff_DefaultValues()
    {
        var diff = new FileDiff();
        Assert.Equal(string.Empty, diff.FileName);
        Assert.Equal(string.Empty, diff.OldFilePath);
        Assert.Equal(string.Empty, diff.NewFilePath);
        Assert.Empty(diff.DiffItems);
    }

    [Fact]
    public void FileDiff_AddDiff_AddsItemDiff()
    {
        var diff = new FileDiff();
        diff.AddDiff("key1", DiffType.Added, newValue: "new");

        Assert.Single(diff.DiffItems);
        Assert.Equal("key1", diff.DiffItems[0].Key);
        Assert.Equal(DiffType.Added, diff.DiffItems[0].DiffType);
        Assert.Equal("new", diff.DiffItems[0].NewValue);
        Assert.Equal("", diff.DiffItems[0].OldValue);
    }

    [Fact]
    public void FileDiff_AddDiff_MultipleDiffs()
    {
        var diff = new FileDiff();
        diff.AddDiff("added", DiffType.Added, newValue: "new");
        diff.AddDiff("removed", DiffType.Removed, oldValue: "old");
        diff.AddDiff("changed", DiffType.Modified, newValue: "new", oldValue: "old");

        Assert.Equal(3, diff.DiffItems.Count);
    }

    [Fact]
    public void FileDiff_AddDiff_WithOldAndNewValues()
    {
        var diff = new FileDiff();
        diff.AddDiff("setting", DiffType.Modified, newValue: "100", oldValue: "50");

        var item = diff.DiffItems[0];
        Assert.Equal("50", item.OldValue);
        Assert.Equal("100", item.NewValue);
    }

    // =========== 2. ItemDiff ===========

    [Fact]
    public void ItemDiff_StoresAllProperties()
    {
        var item = new ItemDiff
        {
            Key = "TestKey",
            DiffType = DiffType.Modified,
            OldValue = "old",
            NewValue = "new",
        };

        Assert.Equal("TestKey", item.Key);
        Assert.Equal(DiffType.Modified, item.DiffType);
        Assert.Equal("old", item.OldValue);
        Assert.Equal("new", item.NewValue);
    }

    // =========== 3. ModDiff ===========

    [Fact]
    public void ModDiff_DefaultValues()
    {
        var diff = new ModDiff();
        Assert.Null(diff.OldMod);
        Assert.Null(diff.NewMod);
        Assert.Empty(diff.FileDiffs);
    }

    [Fact]
    public void ModDiff_StoresAllProperties()
    {
        var diff = new ModDiff
        {
            Name = "TestMod",
            DiffType = DiffType.Added,
        };

        Assert.Equal("TestMod", diff.Name);
        Assert.Equal(DiffType.Added, diff.DiffType);
    }

    // =========== 4. DiffType Enum ===========

    [Fact]
    public void DiffType_HasExpectedValues()
    {
        Assert.Equal(-1, (int)DiffType.Unchanged);
        Assert.Equal(1, (int)DiffType.Added);
        Assert.Equal(2, (int)DiffType.Removed);
        Assert.Equal(3, (int)DiffType.Modified);
    }

    // =========== 5. DatItemType Enum ===========

    [Fact]
    public void DatItemType_HasExpectedValues()
    {
        Assert.Equal(-1, (int)DatItemType.Empty);
        Assert.Equal(1, (int)DatItemType.Pair);
        Assert.Equal(2, (int)DatItemType.Block);
    }
}
