using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Readers;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class TextFileReaderTests
{
    private readonly TextFileReader _reader = new();

    // =========== 1. Simple Pair Parsing ===========

    [Fact]
    public void FromText_SinglePair_ParsesCorrectly()
    {
        var text = "Key=Value";
        var datFile = _reader.FromText(text, SupportedFormats.HDMain);

        var root = datFile.Root;
        Assert.Single(root.Children);

        var pair = root.Children[0];
        Assert.Equal(DatItemType.Pair, pair.Type);
        Assert.Equal("Key", pair.Name);
        Assert.Equal("Value", pair.Value);
    }

    [Fact]
    public void FromText_MultiplePairs_ParsesAll()
    {
        var text = "A=1\nB=2\nC=3";
        var datFile = _reader.FromText(text, SupportedFormats.HDMain);

        Assert.Equal(3, datFile.Root.Children.Count);
        Assert.Equal("A", datFile.Root.Children[0].Name);
        Assert.Equal("1", datFile.Root.Children[0].Value);
        Assert.Equal("B", datFile.Root.Children[1].Name);
        Assert.Equal("C", datFile.Root.Children[2].Name);
    }

    // =========== 2. Block Parsing ===========

    [Fact]
    public void FromText_SimpleBlock_ParsesCorrectly()
    {
        var text = "Section ~{\nKey=Value\n}";
        var datFile = _reader.FromText(text, SupportedFormats.HDMain);

        var block = datFile.Root.Children[0];
        Assert.Equal(DatItemType.Block, block.Type);
        Assert.Equal("Section", block.Name);
        Assert.False(block.Sorted);
        Assert.Single(block.Children);
        Assert.Equal("Key", block.Children[0].Name);
    }

    [Fact]
    public void FromText_SortedBlock_DetectsSortedFlag()
    {
        var text = "Data ^{\nKey=Value\n}";
        var datFile = _reader.FromText(text, SupportedFormats.HDMain);

        var block = datFile.Root.Children[0];
        Assert.True(block.Sorted);
    }

    [Fact]
    public void FromText_UnsortedBlock_DetectsUnsortedFlag()
    {
        var text = "Data ~{\nKey=Value\n}";
        var datFile = _reader.FromText(text, SupportedFormats.HDMain);

        var block = datFile.Root.Children[0];
        Assert.False(block.Sorted);
    }

    // =========== 3. Nested Blocks ===========

    [Fact]
    public void FromText_NestedBlocks_ParsesHierarchy()
    {
        var text = """
            Outer ~{
            Inner ~{
            Key=Value
            }
            }
            """;

        var datFile = _reader.FromText(text, SupportedFormats.HDMain);
        var outer = datFile.Root.Children[0];

        Assert.Equal("Outer", outer.Name);
        Assert.Single(outer.Children);

        var inner = outer.Children[0];
        Assert.Equal("Inner", inner.Name);
        Assert.Single(inner.Children);
        Assert.Equal("Key", inner.Children[0].Name);
    }

    // =========== 4. Path Construction ===========

    [Fact]
    public void FromText_Pairs_SetPathCorrectly()
    {
        var text = """
            Block ~{
            Key=Value
            }
            """;

        var datFile = _reader.FromText(text, SupportedFormats.HDMain);
        var pair = datFile.Root.Children[0].Children[0];

        Assert.Equal("Block.Key", pair.Path);
    }

    [Fact]
    public void FromText_NestedPath_BuildsDotSeparatedPath()
    {
        var text = """
            A ~{
            B ~{
            C=X
            }
            }
            """;

        var datFile = _reader.FromText(text, SupportedFormats.HDMain);
        var c = datFile.Root.Children[0].Children[0].Children[0];

        Assert.Equal("A.B.C", c.Path);
    }

    // =========== 5. Parent References ===========

    [Fact]
    public void FromText_ChildItems_HaveParentReferences()
    {
        var text = """
            Parent ~{
            Child=Value
            }
            """;

        var datFile = _reader.FromText(text, SupportedFormats.HDMain);
        var parent = datFile.Root.Children[0];
        var child = parent.Children[0];

        Assert.Same(parent, child.Parent);
    }

    // =========== 6. Robots Mode ===========

    [Fact]
    public void FromText_RobotsMode_SetsIsRobotsFlag()
    {
        var text = "Section {\nKey=Value\n}";
        var datFile = _reader.FromText(text, SupportedFormats.HDMain, isRobots: true);

        var block = datFile.Root.Children[0];
        Assert.True(block.IsRobots);
    }

    // =========== 7. Comments ===========

    [Fact]
    public void FromText_InlineSlashes_ArePreservedInValues()
    {
        // A '//' inside a value is kept verbatim so URLs/paths aren't truncated
        // (e.g. https://…); only whole-line comments are dropped.
        var text = "Key=Value //this is a comment";
        var datFile = _reader.FromText(text, SupportedFormats.HDMain);

        var pair = datFile.Root.Children[0];
        Assert.Equal("Key", pair.Name);
        Assert.Equal("Value //this is a comment", pair.Value);
    }

    // =========== 8. Format ===========

    [Fact]
    public void FromText_StoresFormat()
    {
        var datFile = _reader.FromText("K=V", SupportedFormats.ReloadMain);
        Assert.Equal(SupportedFormats.ReloadMain, datFile.Format);
    }

    // =========== 9. Empty Input ===========

    [Fact]
    public void FromText_EmptyInput_ReturnsEmptyRoot()
    {
        var datFile = _reader.FromText("", SupportedFormats.HDMain);
        Assert.NotNull(datFile.Root);
    }

    // =========== 10. Complex Structure ===========

    [Fact]
    public void FromText_ComplexStructure_ParsesCorrectly()
    {
        var text = """
            TopKey=TopValue
            Section1 ~{
            A=1
            B=2
            SubSection ^{
            C=3
            }
            }
            Section2 ~{
            D=4
            }
            """;

        var datFile = _reader.FromText(text, SupportedFormats.HDMain);
        var root = datFile.Root;

        Assert.Equal(3, root.Children.Count);

        // TopKey pair
        Assert.Equal(DatItemType.Pair, root.Children[0].Type);
        Assert.Equal("TopKey", root.Children[0].Name);

        // Section1 block
        var section1 = root.Children[1];
        Assert.Equal(DatItemType.Block, section1.Type);
        Assert.Equal("Section1", section1.Name);
        Assert.Equal(3, section1.Children.Count);

        // SubSection within Section1
        var subSection = section1.Children[2];
        Assert.Equal("SubSection", subSection.Name);
        Assert.True(subSection.Sorted);
        Assert.Single(subSection.Children);

        // Section2 block
        Assert.Equal("Section2", root.Children[2].Name);
    }
}
