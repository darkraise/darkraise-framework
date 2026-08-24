namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

public class NodeGraphShapeModelTests
{
    [Fact]
    public void StyleNotifiesOnEveryFieldChange()
    {
        var style = new GraphNodeStyle();
        int changes = 0;
        style.Changed = () => changes++;

        style.Fill = new Color(1, 2, 3);
        style.Stroke = new Color(4, 5, 6);
        style.StrokeWidth = 3f;
        style.Dash = GraphDash.Dashed;
        style.CustomDash = DashStyle.Dash(2f, 2f);
        style.CornerRadius = 8f;
        style.TextColor = new Color(7, 8, 9);
        style.FontSize = 14f;
        style.LabelPlacement = LabelPlacement.Below;

        Assert.Equal(9, changes);
    }

    [Fact]
    public void StyleDoesNotNotifyForANoOpWrite()
    {
        var style = new GraphNodeStyle { Fill = new Color(1, 2, 3) };
        int changes = 0;
        style.Changed = () => changes++;

        style.Fill = new Color(1, 2, 3);
        style.Dash = GraphDash.Solid;

        Assert.Equal(0, changes);
    }

    [Fact]
    public void ShapeDataNotifiesAndCopiesCompartments()
    {
        var data = new GraphShapeData();
        int changes = 0;
        data.Changed = () => changes++;
        var source = new List<IReadOnlyList<string>> { new[] { "+ name: string" }, new[] { "+ Save()" } };

        data.Compartments = source;
        source.Clear();

        Assert.Equal(2, data.Compartments.Count);
        Assert.Equal(1, changes);
    }

    [Theory]
    [InlineData(GraphDash.Solid, true)]
    [InlineData(GraphDash.Dashed, false)]
    [InlineData(GraphDash.Dotted, false)]
    public void ResolveMapsTheNamedDashes(GraphDash dash, bool solid)
    {
        var resolved = GraphDashStyles.Resolve(dash, null);
        Assert.Equal(solid, resolved.Equals(DashStyle.Solid));
    }

    [Fact]
    public void ResolveUsesTheCustomPatternOnlyForCustom()
    {
        var custom = DashStyle.Dash(9f, 1f);
        Assert.Equal(custom, GraphDashStyles.Resolve(GraphDash.Custom, custom));
        Assert.Equal(DashStyle.Solid, GraphDashStyles.Resolve(GraphDash.Custom, null));
        Assert.NotEqual(custom, GraphDashStyles.Resolve(GraphDash.Dashed, custom));
    }

    [Fact]
    public void TheShapeEnumCarriesAllThreeSets()
    {
        var names = Enum.GetNames<GraphShape>();
        Assert.Contains("StickyNote", names);
        Assert.Contains("UmlClass", names);
        Assert.Contains("BpmnLane", names);
        Assert.Equal(32, names.Length);
    }
}
