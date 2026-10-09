namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewTrailingColumnsTests
{
    public TreeViewTrailingColumnsTests() => ThemeManager.Initialize();

    private const int W = 220;
    private const int H = 200;

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    // Alpha: VIP badge (col 0) + count "5" (col 1); Beta: count "5" (col 1) only;
    // Gamma: VIP badge (col 0) only. Distinct decoration sets across three rows.
    private static TreeView Tree(bool align)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = 24,
            AlignTrailingColumns = align,
        };

        var alpha = new TreeNode { Text = "Alpha" };
        alpha.TrailingDecorations.Add(TreeDecoration.Badge("VIP", SemanticVariant.Warning, column: 0));
        alpha.TrailingDecorations.Add(TreeDecoration.Muted("5", column: 1));

        var beta = new TreeNode { Text = "Beta" };
        beta.TrailingDecorations.Add(TreeDecoration.Muted("5", column: 1));

        var gamma = new TreeNode { Text = "Gamma" };
        gamma.TrailingDecorations.Add(TreeDecoration.Badge("VIP", SemanticVariant.Warning, column: 0));

        tree.Nodes.Add(alpha);
        tree.Nodes.Add(beta);
        tree.Nodes.Add(gamma);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    private static RecordingDrawingContext Render(TreeView t)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(t, ctx, W, H);
        return ctx;
    }

    private static float TextRight(RecordingDrawingContext.RecordedText t) => t.X + t.W;

    private static float RectRight(RecordingDrawingContext.RecordedRect r) => r.X + r.W;

    private static bool Close(float a, float b) => System.MathF.Abs(a - b) < 0.5f;

    [Fact]
    public void Aligned_Counts_ShareRightEdge()
    {
        var ctx = Render(Tree(align: true));
        var counts = ctx.Texts.Where(t => t.Text == "5").ToList();
        Assert.Equal(2, counts.Count);
        Assert.True(Close(TextRight(counts[0]), TextRight(counts[1])), "count column right edge must match across rows");
    }

    [Fact]
    public void Aligned_Badges_ShareRightEdge_AndSitLeftOfCounts()
    {
        var ctx = Render(Tree(align: true));
        var warn = ThemeManager.Current.Warning.Base;
        var badges = ctx.Rects.Where(r => r.Op == "FillRoundedRect" && SameRgb(r.Color, warn)).ToList();
        Assert.Equal(2, badges.Count); // Alpha + Gamma
        Assert.True(Close(RectRight(badges[0]), RectRight(badges[1])), "badge column right edge must match across rows");

        var count = ctx.Texts.First(t => t.Text == "5");
        Assert.True(RectRight(badges[0]) < TextRight(count) - 0.5f, "badge column must sit left of the count column");
    }

    [Fact]
    public void Aligned_Labels_ShareRightBound()
    {
        var ctx = Render(Tree(align: true));
        var rights = new[] { "Alpha", "Beta", "Gamma" }.Select(name => TextRight(ctx.Texts.First(t => t.Text == name))).ToArray();
        Assert.True(rights.Max() - rights.Min() < 0.5f, "labels must clip to the same trailing block left edge");
    }

    [Fact]
    public void NotAligned_BadgeOnlyRow_PacksBadgeFlushRight()
    {
        // Opt-out guard: with alignment off, each row packs its own decorations flush right, so the
        // badge-only row's badge lands at the same right edge the count-only row uses.
        var ctx = Render(Tree(align: false));
        var warn = ThemeManager.Current.Warning.Base;
        var badgeRightMost = ctx.Rects.Where(r => r.Op == "FillRoundedRect" && SameRgb(r.Color, warn)).Max(RectRight);
        var countRightMost = ctx.Texts.Where(t => t.Text == "5").Max(TextRight);
        Assert.True(Close(badgeRightMost, countRightMost), "packed layout must be unchanged by the opt-out");
    }

    [Fact]
    public void Aligned_NegativeColumn_DoesNotThrow_AndIsNotPainted()
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = 24,
            AlignTrailingColumns = true,
        };

        var normal = new TreeNode { Text = "Normal" };
        normal.TrailingDecorations.Add(TreeDecoration.Muted("5", column: 0));

        var stray = new TreeNode { Text = "Stray" };
        stray.TrailingDecorations.Add(TreeDecoration.Muted("orphan", column: -1));

        tree.Nodes.Add(normal);
        tree.Nodes.Add(stray);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));

        var ctx = Render(tree);

        Assert.DoesNotContain(ctx.Texts, t => t.Text == "orphan");
    }

    [Fact]
    public void Aligned_HoveredActionsRow_LabelClampsToTrailingBlockLeft()
    {
        var tree = Tree(align: true);
        var alpha = tree.Nodes[0];
        alpha.Actions.Add(new TreeNodeAction { Icon = IconKind.Folder, OnClick = static _ => { } });

        int chipX = W - 12; // inside the right-edge action chip
        int rowY = 12; // first row, NodeHeight / 2
        tree.OnMouseMove(chipX, rowY); // hover so actions paint instead of decorations

        var ctx = Render(tree);

        var hoveredLabel = ctx.Texts.First(t => t.Text == "Alpha");
        var nonHoveredLabel = ctx.Texts.First(t => t.Text == "Beta");
        Assert.True(
            Close(TextRight(hoveredLabel), TextRight(nonHoveredLabel)),
            "hovered row's label must clip to the same trailing block left edge as a non-hovered row"
        );
    }
}
