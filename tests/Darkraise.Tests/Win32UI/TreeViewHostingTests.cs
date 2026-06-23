namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewHostingTests
{
    public TreeViewHostingTests() => ThemeManager.Initialize();

    private sealed class ProbeControl : Control
    {
        public static readonly Color Sentinel = Color.FromArgb(255, 5, 6, 7);
        public bool Disposed;
        public int Downs;

        public ProbeControl() => UsesBoxModel = true;

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area) =>
            ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, Sentinel);

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            Downs++;
        }

        protected override void OnDisposing()
        {
            base.OnDisposing();
            Disposed = true;
        }
    }

    private static TreeView Single(TreeNode node)
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 24,
        };
        tree.Nodes.Add(node);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        return tree;
    }

    private static RecordingDrawingContext Render(Control c)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(c, ctx, 200, 200);
        return ctx;
    }

    [Fact]
    public void HostedContent_Rendered_WhenVisible()
    {
        var probe = new ProbeControl();
        var tree = Single(new TreeNode { Text = "X", HostedContent = probe });
        var ctx = Render(tree);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color.R == 5 && r.Color.G == 6 && r.Color.B == 7);
    }

    [Fact]
    public void HostedContent_Disposed_OnRemoval()
    {
        var probe = new ProbeControl();
        var tree = Single(new TreeNode { Text = "X", HostedContent = probe });
        Render(tree); // realize the hosted control

        tree.Nodes.Clear();
        tree.RefreshNodes(); // prune → dispose orphaned hosts

        Assert.True(probe.Disposed);
    }

    [Fact]
    public void HostedContent_Click_RoutedToControl()
    {
        var probe = new ProbeControl();
        var tree = Single(new TreeNode { Text = "X", HostedContent = probe });
        Render(tree);

        tree.OnMouseDown(MouseButton.Left, 100, 12); // inside the hosted content rect of row 0

        Assert.True(probe.Downs > 0);
    }
}
