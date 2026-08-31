namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphJsonV4Tests
{
    public NodeGraphJsonV4Tests() => ThemeManager.Initialize();

    private const string VersionThreeNoStyle = """
        {"version":3,"nodes":[{"id":"a","type":"default","x":0,"y":0}],"edges":[]}
        """;

    private const string VersionThreeExplicitBelow = """
        {"version":3,"nodes":[{"id":"a","type":"default","x":0,"y":0,"style":{"labelPlacement":"Below"}}],"edges":[]}
        """;

    private const string VersionFourNoStyle = """
        {"version":4,"nodes":[{"id":"a","type":"default","x":0,"y":0}],"edges":[]}
        """;

    private const string VersionFourExplicitNull = """
        {"version":4,"nodes":[{"id":"a","type":"default","x":0,"y":0,"style":{"labelPlacement":null}}],"edges":[]}
        """;

    private static NodeGraph Inheriting(LabelPlacement placement)
    {
        var graph = new NodeGraph();
        graph.Options.Nodes.LabelPlacement = placement;
        return graph;
    }

    [Fact]
    public void TheWriterAnnouncesVersionFour()
    {
        Assert.Contains("\"version\":4", new NodeGraph().ToJson());
    }

    [Fact]
    public void AVersionThreeDocumentStillMeansInsideEvenWhereItSaidNothing()
    {
        var graph = Inheriting(LabelPlacement.Below);
        graph.LoadJson(VersionThreeNoStyle);

        Assert.Equal(LabelPlacement.Inside, graph.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void AVersionThreeDocumentKeepsAnExplicitPlacement()
    {
        var graph = Inheriting(LabelPlacement.Above);
        graph.LoadJson(VersionThreeExplicitBelow);

        Assert.Equal(LabelPlacement.Below, graph.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void AVersionFourDocumentThatSaysNothingInherits()
    {
        var graph = Inheriting(LabelPlacement.Below);
        graph.LoadJson(VersionFourNoStyle);

        Assert.Null(graph.Nodes["a"]!.Style.LabelPlacement);
        Assert.Equal(LabelPlacement.Below, graph.ResolvedLabelPlacement(graph.Nodes["a"]!));
    }

    [Fact]
    public void AnExplicitNullReadsTheSameWayAnAbsentKeyDoes()
    {
        var graph = Inheriting(LabelPlacement.Below);
        graph.LoadJson(VersionFourExplicitNull);

        Assert.Null(graph.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void AnInheritedValueSurvivesAWriteThenReadStillInherited()
    {
        var source = Inheriting(LabelPlacement.Below);
        source.Nodes.Add(new GraphNode { Id = "a" });

        var loaded = Inheriting(LabelPlacement.Below);
        loaded.LoadJson(source.ToJson());

        Assert.Null(loaded.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void APinnedValueEqualToTheHistoricalDefaultStaysPinned()
    {
        var source = Inheriting(LabelPlacement.Below);
        var node = new GraphNode { Id = "a" };
        node.Style.LabelPlacement = LabelPlacement.Inside;
        source.Nodes.Add(node);

        var loaded = Inheriting(LabelPlacement.Below);
        loaded.LoadJson(source.ToJson());

        Assert.Equal(LabelPlacement.Inside, loaded.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void TheNewNodeKeysRoundTrip()
    {
        var source = new NodeGraph();
        source.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Chrome = NodeChrome.None,
                Padding = 7f,
                MinSize = new GraphSize(90f, 45f),
                LabelInFootprint = true,
            }
        );

        var loaded = new NodeGraph();
        loaded.LoadJson(source.ToJson());
        var back = loaded.Nodes["a"]!;

        Assert.Equal(NodeChrome.None, back.Chrome);
        Assert.Equal(7f, back.Padding);
        Assert.Equal(new GraphSize(90f, 45f), back.MinSize);
        Assert.True(back.LabelInFootprint);
    }

    [Fact]
    public void AnUnsetNodeKeyIsOmittedRatherThanWrittenAsItsResolvedValue()
    {
        var graph = new NodeGraph();
        graph.Options.Nodes.Chrome = NodeChrome.None;
        graph.Options.Nodes.Padding = 7f;
        graph.Nodes.Add(new GraphNode { Id = "a" });

        string json = graph.ToJson();

        Assert.DoesNotContain("\"chrome\"", json);
        Assert.DoesNotContain("\"padding\"", json);
        Assert.DoesNotContain("\"minSize\"", json);
        Assert.DoesNotContain("\"labelInFootprint\"", json);
    }

    [Fact]
    public void AWrongKindMinSizeIsAnErrorNotAnAbsentKey()
    {
        var graph = new NodeGraph();
        Assert.Throws<ArgumentException>(() =>
            graph.LoadJson("""{"version":4,"nodes":[{"id":"a","type":"default","x":0,"y":0,"minSize":5}],"edges":[]}""")
        );
    }

    [Fact]
    public void ADocumentFromTheFutureIsStillRefused()
    {
        var graph = new NodeGraph();
        Assert.Throws<ArgumentException>(() => graph.LoadJson("""{ "version": 99, "nodes": [], "edges": [] }"""));
    }

    /// <summary>
    /// Every other key refuses a wrong-kind value with an ArgumentException naming it. zIndex read
    /// its own way and surfaced a JSON-internal exception instead, which is the same refusal wearing
    /// a message that does not say which key was wrong.
    /// </summary>
    [Fact]
    public void AWrongKindZIndexIsRefusedTheWayEveryOtherKeyIs()
    {
        const string Document = """
            {
              "version": 4,
              "nodes": [ { "id": "a", "type": "default", "zIndex": "top" } ],
              "edges": []
            }
            """;
        var graph = new NodeGraph();

        var error = Assert.Throws<ArgumentException>(() => graph.LoadJson(Document));

        Assert.Contains("zIndex", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A fractional zIndex is a well-formed JSON Number, so the kind check alone waves it through;
    /// it takes TryGetInt32 to catch it, and without that the refusal falls back to the same
    /// key-less "unexpected shape" message a wrong-kind value used to produce.
    /// </summary>
    [Fact]
    public void AFractionalZIndexIsRefusedTheWayEveryOtherKeyIs()
    {
        const string Document = """
            {
              "version": 4,
              "nodes": [ { "id": "a", "type": "default", "zIndex": 1.5 } ],
              "edges": []
            }
            """;
        var graph = new NodeGraph();

        var error = Assert.Throws<ArgumentException>(() => graph.LoadJson(Document));

        Assert.Contains("zIndex", error.Message, StringComparison.Ordinal);
    }
}
