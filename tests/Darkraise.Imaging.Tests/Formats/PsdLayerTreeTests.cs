using System.Collections.Immutable;
using Darkraise.Imaging.Formats.Psd;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Expected structure comes from an independent decode of the file, not from this parser.
public sealed class PsdLayerTreeTests
{
    private static string CorpusDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(dir!.FullName, "assets/verification/corpus/psd");
    }

    private static ImmutableArray<PsdNode> Tree(string name) =>
        PsdLayerTree.Build(
            PsdReader.ReadStructure(File.ReadAllBytes(Path.Combine(CorpusDir(), name))).Layers
        );

    [Fact]
    public void ThirtyFourRecords_CollapseToSixTopLevelNodes()
    {
        var tree = Tree("groups-adjustments-text-rgb8.psd");

        Assert.Equal(6, tree.Length);
        Assert.Equal(3, tree.Count(n => n.IsGroup));
    }

    [Fact]
    public void EachGroupOwnsExactlyTheRecordsBetweenItsDividerAndItsFolder()
    {
        // The counts are the discrimination: a parser that paired folders with the wrong divider,
        // or read the file top-to-bottom, produces different group sizes while still yielding
        // three groups and six top-level nodes.
        var groups = Tree("groups-adjustments-text-rgb8.psd").Where(n => n.IsGroup).ToArray();

        Assert.Equal("Portraits - Sunshine", groups[0].Record.Name);
        Assert.Single(groups[0].Children);
        Assert.Equal("Group 1", groups[1].Record.Name);
        Assert.Equal(18, groups[1].Children.Length);
        Assert.Equal("Group 2", groups[2].Record.Name);
        Assert.Equal(6, groups[2].Children.Length);
    }

    [Fact]
    public void DividerRecordsNeverAppearInTheTree()
    {
        // They are structure, not layers. Emitting them is the classic PSD import bug.
        var tree = Tree("groups-adjustments-text-rgb8.psd");

        Assert.All(Flatten(tree), n => Assert.NotEqual("</Layer group>", n.Record.Name));
        Assert.All(Flatten(tree), n => Assert.NotEqual(PsdSectionKind.Divider, n.Record.Section));
    }

    [Fact]
    public void EveryNonDividerRecordSurvivesSomewhereInTheTree()
    {
        // 34 records less 3 dividers = 31 nodes. Guards against children being dropped on the floor
        // when a group closes.
        var psd = PsdReader.ReadStructure(
            File.ReadAllBytes(Path.Combine(CorpusDir(), "groups-adjustments-text-rgb8.psd"))
        );

        Assert.Equal(31, Flatten(PsdLayerTree.Build(psd.Layers)).Count());
        Assert.Equal(34, psd.Layers.Length);
    }

    [Fact]
    public void AFileWithoutGroups_IsAFlatTree()
    {
        var tree = Tree("blendmodes-rgb8.psd");

        Assert.Equal(7, tree.Length);
        Assert.All(tree, n => Assert.False(n.IsGroup));
        Assert.All(tree, n => Assert.Empty(n.Children));
    }

    private static IEnumerable<PsdNode> Flatten(ImmutableArray<PsdNode> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            foreach (var c in Flatten(n.Children))
            {
                yield return c;
            }
        }
    }
}
