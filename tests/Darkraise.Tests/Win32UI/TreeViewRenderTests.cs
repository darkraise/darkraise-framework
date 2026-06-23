namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewRenderTests
{
    public TreeViewRenderTests() => ThemeManager.Initialize();

    private const int W = 220;
    private const int H = 200;
    private const int NodeH = 24;

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    private static RecordingDrawingContext Render(Control c) => RenderInternal(c);

    private static RecordingDrawingContext RenderInternal(Control c)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(c, ctx, W, H);
        return ctx;
    }

    private static TreeView Tree(bool focused, out TreeNode selected, Action<TreeView>? configure = null)
    {
        var tree = new TreeView
        {
            Width = W,
            Height = H,
            NodeHeight = NodeH,
        };
        var a = new TreeNode { Text = "Alpha" };
        var b = new TreeNode { Text = "Beta" };
        var c = new TreeNode { Text = "Gamma" };
        tree.Nodes.Add(a);
        tree.Nodes.Add(b);
        tree.Nodes.Add(c);
        configure?.Invoke(tree);
        tree.RefreshNodes();
        tree.SelectedNode = b;
        selected = b;
        tree.IsVisualNode = true;
        tree.IsFocused = focused;
        tree.ArrangeOverride(new Rectangle(0, 0, W, H));
        return tree;
    }

    [Fact]
    public void Selected_Focused_UsesTintedFill()
    {
        var tree = Tree(focused: true, out _);
        var ctx = Render(tree);

        var expected = Color.Lerp(ThemeManager.Current.Surface3, ThemeManager.Current.Primary.Base, 0.20f);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, expected));
    }

    [Fact]
    public void Selected_Unfocused_UsesSurface3()
    {
        var tree = Tree(focused: false, out _);
        var ctx = Render(tree);

        var surface3 = ThemeManager.Current.Surface3;
        var tinted = Color.Lerp(surface3, ThemeManager.Current.Primary.Base, 0.20f);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, surface3));
        // The accent-tinted fill must NOT appear when unfocused.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, tinted) && !SameRgb(tinted, surface3));
    }

    [Fact]
    public void SelectedText_NotInverted()
    {
        var tree = Tree(focused: true, out var selected);
        var ctx = Render(tree);

        var fg = ThemeManager.Current.Foreground;
        var inverted = ThemeManager.Current.Primary.Foreground;
        var label = Assert.Single(ctx.Texts, t => t.Text == selected.Text);
        Assert.True(SameRgb(label.Color, fg), "selected label should use the normal foreground");
        Assert.False(
            SameRgb(label.Color, inverted) && !SameRgb(fg, inverted),
            "selected label must not invert to Primary.Foreground"
        );
    }

    [Fact]
    public void Focused_CursorOutline_IsDrawn()
    {
        var tree = Tree(focused: true, out _);
        var ctx = Render(tree);

        var primary = ThemeManager.Current.Primary.Base;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, primary) && r.Thickness == 1f);
    }

    [Fact]
    public void Unfocused_NoCursorOutline()
    {
        var tree = Tree(focused: false, out _);
        var ctx = Render(tree);

        var primary = ThemeManager.Current.Primary.Base;
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, primary) && r.Thickness == 1f);
    }
}
