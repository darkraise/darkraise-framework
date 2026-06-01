using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class DatItemExtensionsTests
{
    // =========== 1. IsSameItem ===========

    [Fact]
    public void IsSameItem_SameTypeAndPath_ReturnsTrue()
    {
        var item1 = new DatItem { Type = DatItemType.Pair, Path = "Block.Key" };
        var item2 = new DatItem { Type = DatItemType.Pair, Path = "Block.Key" };

        Assert.True(item1.IsSameItem(item2));
    }

    [Fact]
    public void IsSameItem_DifferentType_ReturnsFalse()
    {
        var item1 = new DatItem { Type = DatItemType.Pair, Path = "Block.Key" };
        var item2 = new DatItem { Type = DatItemType.Block, Path = "Block.Key" };

        Assert.False(item1.IsSameItem(item2));
    }

    [Fact]
    public void IsSameItem_DifferentPath_ReturnsFalse()
    {
        var item1 = new DatItem { Type = DatItemType.Pair, Path = "A.Key" };
        var item2 = new DatItem { Type = DatItemType.Pair, Path = "B.Key" };

        Assert.False(item1.IsSameItem(item2));
    }

    // =========== 2. Flatten ===========

    [Fact]
    public void Flatten_PairsOnly_ReturnsAllPairs()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Level = -1,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "A",
                    Value = "1",
                },
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "B",
                    Value = "2",
                },
            ],
        };

        var flat = root.Flatten();
        Assert.Equal(2, flat.Count);
        Assert.Equal("A", flat[0].Name);
        Assert.Equal("B", flat[1].Name);
    }

    [Fact]
    public void Flatten_NestedBlocks_ExtractsAllPairs()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Level = -1,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "Top",
                    Value = "0",
                },
                new DatItem
                {
                    Type = DatItemType.Block,
                    Name = "Sub",
                    Children =
                    [
                        new DatItem
                        {
                            Type = DatItemType.Pair,
                            Name = "Inner",
                            Value = "1",
                        },
                    ],
                },
            ],
        };

        var flat = root.Flatten();
        Assert.Equal(2, flat.Count);
        Assert.Equal("Top", flat[0].Name);
        Assert.Equal("Inner", flat[1].Name);
    }

    [Fact]
    public void Flatten_NoChildren_ReturnsEmpty()
    {
        var item = new DatItem { Type = DatItemType.Block, Children = [] };
        Assert.Empty(item.Flatten());
    }

    [Fact]
    public void Flatten_BlocksOnly_ReturnsEmpty()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Block,
                    Name = "Empty",
                    Children = [],
                },
            ],
        };

        Assert.Empty(root.Flatten());
    }

    // =========== 3. ToBytes / ToStream Round Trip ===========

    [Fact]
    public void ToBytes_Pair_ProducesBinaryData()
    {
        var item = new DatItem
        {
            Type = DatItemType.Pair,
            Name = "Key",
            Value = "Value",
            Level = 0,
        };

        var bytes = item.ToBytes(SupportedFormats.HDMain);
        Assert.NotEmpty(bytes);
        Assert.Equal((byte)DatItemType.Pair, bytes[0]);
    }

    [Fact]
    public void ToBytes_Block_ProducesBinaryData()
    {
        var block = new DatItem
        {
            Type = DatItemType.Block,
            Name = "Section",
            Level = 0,
            Sorted = false,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "K",
                    Value = "V",
                    Level = 1,
                },
            ],
        };

        var bytes = block.ToBytes(SupportedFormats.HDMain);
        Assert.NotEmpty(bytes);
        Assert.Equal((byte)DatItemType.Block, bytes[0]);
    }

    [Fact]
    public void ToBytes_EmptyType_ThrowsInvalidDataException()
    {
        var item = new DatItem { Type = DatItemType.Empty, Level = 0 };
        Assert.Throws<InvalidDataException>(() => item.ToBytes(SupportedFormats.HDMain));
    }
}
