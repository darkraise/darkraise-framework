using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class FormGridTests
{
    public FormGridTests() => ThemeManager.Initialize();

    private static void LayOut(ContainerControl root, int width, int height)
    {
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        root.Measure(new Size(width, height));
        root.ArrangeOverride(new Rectangle(0, 0, width, height));
    }

    private static int AbsoluteX(Control control)
    {
        var x = 0;
        for (var c = control; c is not null; c = c.Parent)
            x += c.X;
        return x;
    }

    [Fact]
    public void Rows_ShareOneRightAlignedLabelColumn_EndingInAColon()
    {
        var grid = new FormGrid();
        var remote = grid.AddRow("Remote", new TextBox());
        var branch = grid.AddRow("Branch name", new TextBox());
        LayOut(grid, 600, 400);

        Assert.Equal("Remote:", remote.Label);
        Assert.Equal("Branch name:", branch.Label);
        Assert.Equal(remote.LabelWidth, branch.LabelWidth);
        Assert.True(remote.LabelWidth > 0);
        Assert.Equal(LabelTextAlign.Right, remote.LabelTextAlign);
        Assert.Equal(Orientation.Horizontal, remote.Orientation);
    }

    [Fact]
    public void ALabelThatEndsInAColon_IsNotDoubled() =>
        Assert.Equal("Path:", new FormGrid().AddRow("Path:", new TextBox()).Label);

    [Fact]
    public void TheLabelColumn_IsCappedAtFortyPercent_AndATrimmedLabelCarriesATooltip()
    {
        var grid = new FormGrid();
        var label = new string('x', 200);
        var row = grid.AddRow(label, new TextBox());
        LayOut(grid, 500, 200);

        Assert.True(row.LabelWidth <= 500 * FormGrid.LabelColumnCap, $"label width {row.LabelWidth}");
        Assert.Equal(label + ":", row.ToolTip);
    }

    [Fact]
    public void InAHorizontalParent_TheCapUsesTheGridsOwnWidth_AndTheFieldKeepsTheRest()
    {
        var row = new Panel { Layout = new StackLayout(Orientation.Horizontal) };
        var grid = new FormGrid { Width = 500 };
        var field = grid.AddRow(new string('x', 200), new TextBox());
        row.Add(grid);
        LayOut(row, 900, 200);

        Assert.True(field.LabelWidth <= 500 * FormGrid.LabelColumnCap, $"label width {field.LabelWidth}");
        Assert.True(field.Input!.Width >= 500 - 500 * FormGrid.LabelColumnCap - 1, $"field width {field.Input.Width}");
    }

    [Fact]
    public void SpanRows_StartAtTheFieldColumn()
    {
        var grid = new FormGrid();
        var row = grid.AddRow("Remote", new TextBox());
        var prune = new CheckBox { Text = "Prune deleted branches" };
        grid.AddSpan(prune);
        LayOut(grid, 600, 400);

        Assert.Equal(AbsoluteX(row.Input!), AbsoluteX(prune));
    }

    [Fact]
    public void Rows_AreAtLeastControlHeight()
    {
        var grid = new FormGrid();
        var row = grid.AddRow("Remote", new Label { Text = "origin" });
        LayOut(grid, 600, 400);

        Assert.True(row.Height >= ThemeManager.Current.ControlHeight, $"row height {row.Height}");
    }

    [Fact]
    public void AFieldTallerThanOneLine_KeepsItsLabelOnTheFirstLine()
    {
        var grid = new FormGrid();
        var single = grid.AddRow("Subject", new TextBox());
        var tall = grid.AddRow("Message", new Textarea { Height = ThemeManager.Current.ControlHeight * 4 });
        LayOut(grid, 600, 400);

        Assert.Equal(LabelAlign.Center, single.LabelAlign);
        Assert.Equal(LabelAlign.Start, tall.LabelAlign);
    }

    [Fact]
    public void ARequiredRow_MeasuresItsLabelWithTheMarker()
    {
        var plain = new FormGrid();
        var optional = plain.AddRow("Remote", new TextBox());
        var marked = new FormGrid();
        var required = marked.AddRow("Remote", new TextBox());
        required.Required = true;
        LayOut(plain, 600, 400);
        LayOut(marked, 600, 400);

        Assert.True(required.LabelWidth > optional.LabelWidth, $"{required.LabelWidth} vs {optional.LabelWidth}");
    }

    [Fact]
    public void Headings_AndDividers_AreAddedInOrder()
    {
        var grid = new FormGrid();
        var heading = grid.AddHeading("Commits");
        grid.AddDivider();
        grid.AddRow("Author", new TextBox());

        Assert.Equal("Commits", heading.Text);
        Assert.Same(heading, grid.Children[0]);
        Assert.Equal(3, grid.Children.Count);
        Assert.IsType<Field>(grid.Children[2]);
    }
}
