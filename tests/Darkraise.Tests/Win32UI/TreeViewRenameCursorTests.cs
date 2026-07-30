using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// While an inline rename editor is open, the pointer is over a text field, not over a row —
/// so it must show the I-beam, not the row's hand cursor.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewRenameCursorTests
{
    public TreeViewRenameCursorTests() => ThemeManager.Initialize();

    private static (TreeView Tree, TreeNode Node) TreeWithTwoNodes()
    {
        var tree = new TreeView
        {
            Width = 240,
            Height = 200,
            NodeHeight = 24,
        };
        var first = new TreeNode { Text = "first" };
        var second = new TreeNode { Text = "second" };
        tree.Nodes.Add(first);
        tree.Nodes.Add(second);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 240, 200));
        return (tree, first);
    }

    [Fact]
    public void Cursor_OverRowWithNoRenameOpen_IsHand()
    {
        var (tree, _) = TreeWithTwoNodes();

        tree.OnMouseMove(60, 5);

        Assert.Equal(CursorType.Hand, tree.Cursor);
    }

    [Fact]
    public void Cursor_InsideOpenRenameEditor_IsIBeam()
    {
        var (tree, node) = TreeWithTwoNodes();
        tree.BeginRename(node);
        Assert.True(tree.IsRenaming);

        var rect = tree.RenameRectForTest(0)!.Value;
        tree.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(CursorType.IBeam, tree.Cursor);
    }

    [Fact]
    public void Cursor_OnADifferentRowWhileRenaming_StaysHand()
    {
        var (tree, node) = TreeWithTwoNodes();
        tree.BeginRename(node);

        var rect = tree.RenameRectForTest(1)!.Value;
        tree.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(CursorType.Hand, tree.Cursor);
    }

    [Fact]
    public void Cursor_AfterRenameCancelled_ReturnsToHand()
    {
        var (tree, node) = TreeWithTwoNodes();
        tree.BeginRename(node);
        var rect = tree.RenameRectForTest(0)!.Value;
        tree.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        tree.CancelRename();
        tree.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(CursorType.Hand, tree.Cursor);
    }
}
