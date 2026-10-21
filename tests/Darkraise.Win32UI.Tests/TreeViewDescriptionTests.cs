namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A node's description is the muted text after its label (a file's folder, say). The label is what tells rows
/// apart, so when the row runs short the description gives way first and the label trims only on its own.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewDescriptionTests
{
    public TreeViewDescriptionTests() => ThemeManager.Initialize();

    private const int H = 100;
    private const string Name = "Lang.dat";
    private const string Folder = "CFG/Rus/A/Deeply/Nested/Folder/Path";

    private static RecordingDrawingContext Paint(int width, TreeNode node)
    {
        var tree = new TreeView
        {
            Width = width,
            Height = H,
            NodeHeight = 24,
        };
        tree.Nodes.Add(node);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, width, H));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(tree, ctx, width, H);
        return ctx;
    }

    private static float NaturalWidth(string text) =>
        new RecordingDrawingContext()
            .MeasureText(text, ThemeManager.Current.FontFamily, ThemeManager.Current.FontSizeMd, 0)
            .Width;

    [Fact]
    public void Description_FollowsTheLabel_MutedAndTrimmed()
    {
        var ctx = Paint(200, new TreeNode { Text = Name, Description = Folder });
        var label = ctx.Texts.Single(t => t.Text == Name);
        var description = ctx.Texts.Single(t => t.Text == Folder);

        Assert.True(description.X >= label.X + NaturalWidth(Name), "the description starts after the whole label");
        Assert.True(description.Trim, "an overflowing description must end in an ellipsis");
        Assert.Equal(ThemeManager.Current.ForegroundMuted, description.Color);
        Assert.True(description.X + description.W <= 200, "the description stays inside the row");
    }

    [Fact]
    public void Label_KeepsItsNaturalWidth_WhenADescriptionFollows()
    {
        var ctx = Paint(200, new TreeNode { Text = Name, Description = Folder });
        var label = ctx.Texts.Single(t => t.Text == Name);

        Assert.True(label.W >= NaturalWidth(Name), $"label box {label.W} must hold the whole name ({NaturalWidth(Name)})");
    }

    [Fact]
    public void LabelTooWideAlone_Trims_AndTheDescriptionIsNotDrawn()
    {
        const string longName = "A very long file name that cannot fit in this row.txt";
        var ctx = Paint(120, new TreeNode { Text = longName, Description = Folder });
        var label = ctx.Texts.Single(t => t.Text == longName);

        Assert.True(label.Trim);
        Assert.True(label.X + label.W <= 120);
        Assert.DoesNotContain(ctx.Texts, t => t.Text == Folder);
    }

    [Fact]
    public void Description_StopsBeforeTheTrailingDecorations()
    {
        var node = new TreeNode { Text = Name, Description = Folder };
        node.TrailingDecorations.Add(TreeDecoration.Muted("40%"));
        var ctx = Paint(200, node);
        var description = ctx.Texts.Single(t => t.Text == Folder);
        var percent = ctx.Texts.Single(t => t.Text == "40%");

        Assert.True(description.X + description.W <= percent.X, "the description must not run under the decoration");
    }

    [Fact]
    public void Description_IsDrawnOnlyWhenAFewCharactersFit_NeverAsASliver()
    {
        float least = NaturalWidth(Folder[..3] + "…");
        for (int width = 60; width <= 200; width += 2)
        {
            var node = new TreeNode { Text = Name, Description = Folder };
            node.TrailingDecorations.Add(TreeDecoration.Muted("33%"));
            var description = Paint(width, node).Texts.Where(t => t.Text == Folder).Select(t => t.W).ToList();

            Assert.True(
                description.All(w => w >= least),
                $"at {width}px the description got {string.Join(",", description)}px, under {least}"
            );
        }
    }

    [Fact]
    public void EmptyDescription_DrawsOnlyTheLabel()
    {
        var ctx = Paint(200, new TreeNode { Text = Name, Description = "" });

        Assert.Equal(Name, Assert.Single(ctx.Texts).Text);
    }
}
