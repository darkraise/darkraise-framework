namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A node label wider than its row has to end in an ellipsis, not run into the clip edge and lose its
/// last glyph half-drawn — the same rule Label, menu rows and chips already follow.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewLabelTrimTests
{
    public TreeViewLabelTrimTests() => ThemeManager.Initialize();

    private const int W = 120;
    private const int H = 100;
    private const string LongName = "A very long file name that cannot fit in this row.csproj";

    private static RecordingDrawingContext Paint(params string[] names)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = 24,
        };
        foreach (string name in names)
            tree.Nodes.Add(new TreeNode { Text = name });
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(tree, ctx, W, H);
        return ctx;
    }

    [Fact]
    public void Label_IsPaintedWithEllipsisTrimming()
    {
        var label = Paint(LongName).Texts.Single(t => t.Text == LongName);

        Assert.True(label.Trim, "the label is wider than the row, so it must be trimmed with an ellipsis");
    }

    [Fact]
    public void Label_IsBoundedByTheRow()
    {
        var label = Paint(LongName).Texts.Single(t => t.Text == LongName);

        Assert.True(label.X + label.W <= W, $"label right edge {label.X + label.W} must stay inside the {W}px tree");
    }
}
