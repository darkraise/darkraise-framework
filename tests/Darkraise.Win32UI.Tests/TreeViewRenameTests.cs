namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewRenameTests
{
    public TreeViewRenameTests() => ThemeManager.Initialize();

    private static TreeView Tree(out TreeNode node, int count = 3)
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 24,
        };
        node = new TreeNode { Text = "Original" };
        tree.Nodes.Add(node);
        for (int i = 1; i < count; i++)
            tree.Nodes.Add(new TreeNode { Text = $"Other {i}" });
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        return tree;
    }

    /// <summary>
    /// Wires a tree onto a real <see cref="Window"/> + <see cref="InputRouter"/> so presses arrive
    /// the way the framework actually delivers them. Rename-editor tests must go through the router
    /// rather than calling <c>OnMouseDown</c> directly: the router applies its own click focus AFTER
    /// the dispatch, and that step is where the editor's focus bugs live — a direct call skips it
    /// and the test passes vacuously.
    /// </summary>
    private static (TreeView Tree, InputRouter Router) RoutedTree(TreeView tree)
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        window.Add(tree);
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, tree.Width, tree.Height));
        return (tree, router);
    }

    [Fact]
    public void BeginRename_ThenCommit_SetsText_AndRaises()
    {
        var tree = Tree(out var node);
        bool renamed = false;
        string? final = null;
        tree.NodeRenamed += (n, t) =>
        {
            renamed = true;
            final = t;
        };

        tree.BeginRename(node);
        Assert.True(tree.IsRenaming);
        tree.SetRenameTextForTest("Renamed");
        tree.CommitRename();

        Assert.False(tree.IsRenaming);
        Assert.Equal("Renamed", node.Text);
        Assert.True(renamed);
        Assert.Equal("Renamed", final);
    }

    [Fact]
    public void Cancel_LeavesTextUnchanged()
    {
        var tree = Tree(out var node);
        tree.BeginRename(node);
        tree.SetRenameTextForTest("Nope");
        tree.CancelRename();

        Assert.False(tree.IsRenaming);
        Assert.Equal("Original", node.Text);
    }

    [Fact]
    public void Veto_KeepsOldText()
    {
        var tree = Tree(out var node);
        tree.NodeRenaming += a => a.Cancel = true;

        tree.BeginRename(node);
        tree.SetRenameTextForTest("Nope");
        tree.CommitRename();

        Assert.Equal("Original", node.Text);
        Assert.False(tree.IsRenaming);
    }

    [Fact]
    public void Renaming_CanCoerceNewText()
    {
        var tree = Tree(out var node);
        tree.NodeRenaming += a => a.NewText = a.NewText.Trim();

        tree.BeginRename(node);
        tree.SetRenameTextForTest("  Trimmed  ");
        tree.CommitRename();

        Assert.Equal("Trimmed", node.Text);
    }

    [Fact]
    public void Scroll_CancelsRename()
    {
        // Overflow so ScrollToY actually moves: 12 rows * 24 = 288 > 198 view.
        var tree = Tree(out var node, count: 12);
        tree.BeginRename(node);
        Assert.True(tree.IsRenaming);

        tree.ScrollToYForTest(48);
        Assert.False(tree.IsRenaming);
    }

    [Fact]
    public void Collapse_CancelsRename()
    {
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            NodeHeight = 24,
        };
        var child = new TreeNode { Text = "Child" };
        var root = new TreeNode { Text = "Root", IsExpanded = true };
        root.Children.Add(child);
        tree.Nodes.Add(root);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));

        tree.BeginRename(child);
        Assert.True(tree.IsRenaming);

        tree.ToggleNodeForTest(root); // collapse → RebuildFlatList → cancel
        Assert.False(tree.IsRenaming);
    }

    [Fact]
    public void F2_BeginsRename_OnSelectedNode()
    {
        var tree = Tree(out var node);
        tree.SelectedNode = node;
        tree.HandleKeyForTest(0x71, ctrl: false, shift: false);

        Assert.True(tree.IsRenaming);
    }

    [Fact]
    public void Rename_RendersTheEditorsOwnBox_OverTheLabelRect()
    {
        var tree = Tree(out var node);
        tree.BeginRename(node);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(tree, ctx, 200, 200);

        // Painted-path recipe applied to the label rect: the hosted TextBox fills the rect verbatim
        // and paints its own RadiusMd themed box (SurfaceSunken fill inside a 1px border); the host
        // paints no chrome of its own, so the retired SurfaceRaised plate must not appear. Absolute
        // geometry, never read back off RenameRectForTest: an expectation derived from the rect
        // under test moves with any regression that shifted or shrank the editor, so it could never
        // fail. 200 wide, 1px border, 16px chevron slot + 4px lead gap, 4px trailing gutter, no
        // scrollbar (3 rows of 24 fit the 198px view) → label rect (21, 1, 174, 24).
        var t = ThemeManager.Current;
        var fill = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == t.SurfaceSunken);
        Assert.Equal((22, 2, 172, 22), ((int)fill.X, (int)fill.Y, (int)fill.W, (int)fill.H)); // less the 1px border
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == t.SurfaceRaised && (int)r.H <= 24);
    }

    [Fact]
    public void RenameCancelled_PaintsNoEditorBox()
    {
        var tree = Tree(out var node);
        tree.BeginRename(node);
        tree.CancelRename();

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(tree, ctx, 200, 200);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.SurfaceSunken);
    }

    [Fact]
    public void BeginRename_PreselectsTheWholeLabel()
    {
        var tree = Tree(out var node);
        tree.BeginRename(node);

        // data.md's TreeView rename recipe: "text preselected", so F2-then-type replaces the label
        // instead of appending to it. Absolute endpoints — "Original" is 8 characters — never read
        // back off the box's own Text length, which would hold for any selection the code queued.
        Assert.Equal((0, 8), tree.RenameBoxForTest!.PendingSelectionForTest);
    }

    [Fact]
    public void ClickInsideTheOpenRenameEditor_RoutedThroughTheRouter_KeepsTheSessionAndTheEditorsFocus()
    {
        // The hosted editor is not in the tree's child tree, so the router's hit resolves to the
        // TreeView — only the tree's forwarding branch can keep focus on the field. Without it the
        // press falls through to node selection and the router's click focus blurs the editor,
        // committing the very session the click belongs to.
        var (tree, router) = RoutedTree(Tree(out var node));

        tree.BeginRename(node);
        var editor = tree.RenameHostForTest!.Editor;
        Assert.NotNull(editor);
        Assert.Same(editor, router.FocusedControl);

        var rect = tree.RenameHostForTest.EditorRect;
        router.HandleMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.True(tree.IsRenaming); // the press placed a caret; it did not commit-and-close
        Assert.Same(editor, router.FocusedControl); // and the router did not steal focus back to the tree
    }

    [Fact]
    public void RightClickInsideTheOpenRenameEditor_RoutedThroughTheRouter_ReachesTheFieldAndKeepsTheSession()
    {
        // The field's own clipboard menu (TextBox.ShowEditContextMenu) is the whole point of a
        // right-click in a text editor; without forwarding, the press falls through to the tree's
        // node context menu and the router's click focus then blurs the field and commits.
        var (tree, router) = RoutedTree(Tree(out var node));
        bool nodeMenuAsked = false;
        tree.NodeContextMenu = _ =>
        {
            nodeMenuAsked = true;
            return null;
        };

        tree.BeginRename(node);
        var editor = tree.RenameHostForTest!.Editor;
        var rect = tree.RenameHostForTest.EditorRect;
        router.HandleMouseDown(MouseButton.Right, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.True(tree.IsRenaming); // the field owns the gesture — no commit
        Assert.False(nodeMenuAsked); // and no node context menu
        Assert.Same(editor, router.FocusedControl);
    }

    [Fact]
    public void ClickOutsideTheOpenRenameEditor_RoutedThroughTheRouter_StillCommits()
    {
        // The forwarding is rect-scoped, not global: below the editor a press still reaches the
        // tree's own node path, and the router's post-dispatch click focus blurs the field so the
        // Excel-style click-away commit runs exactly as it did before the branch existed.
        var (tree, router) = RoutedTree(Tree(out var node));

        tree.BeginRename(node);
        tree.SetRenameTextForTest("Renamed");

        var rect = tree.RenameHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Bottom + 10); // the row below

        Assert.False(tree.IsRenaming);
        Assert.Equal("Renamed", node.Text);
    }

    [Fact]
    public void RightClickOutsideTheOpenRenameEditor_RoutedThroughTheRouter_StillOpensTheNodeMenu()
    {
        var (tree, router) = RoutedTree(Tree(out var node));
        TreeNode? menuNode = null;
        tree.NodeContextMenu = n =>
        {
            menuNode = n;
            return null;
        };

        tree.BeginRename(node);
        var rect = tree.RenameHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Right, rect.X + rect.Width / 2, rect.Bottom + 10); // the row below

        Assert.NotNull(menuNode);
        Assert.False(tree.IsRenaming); // the click away committed, as before
    }

    // ── Native focus grab ──
    // Found via the rename path: a visual-node TreeView has no HWND, so an unguarded
    // NativeMethods.SetFocus(Handle) is SetFocus(NULL), which strips keyboard focus from the whole
    // thread. The router heals it only when it actually moves focus, which is not every press — so
    // the observable symptom is "click a node, click another node, press F2, nothing opens".
    // Headless there is no thread focus to lose, so the pin is the grab itself, not its aftermath.

    [Fact]
    public void PressOnAHandlelessTree_MakesNoNativeFocusGrab()
    {
        var (tree, router) = RoutedTree(Tree(out _));
        Assert.Equal(IntPtr.Zero, tree.Handle); // premise: a visual-node tree owns no window

        router.HandleMouseDown(MouseButton.Left, 30, 10);

        Assert.Equal(0, tree.NativeFocusGrabsForTest);
    }

    [Fact]
    public void RepeatPressOnAnAlreadyFocusedHandlelessTree_MakesNoNativeFocusGrab()
    {
        // The path that never heals: InputRouter.SetFocus early-returns on a same-control refocus
        // ABOVE its own NativeMethods.SetFocus(_window.Handle) restore, so the second press would
        // strip thread focus with nothing to put it back.
        var (tree, router) = RoutedTree(Tree(out _));

        router.HandleMouseDown(MouseButton.Left, 30, 10);
        router.HandleMouseUp(MouseButton.Left, 30, 10);
        Assert.Same(tree, router.FocusedControl); // the tree is now the focused control
        router.HandleMouseDown(MouseButton.Left, 30, 34); // second press, same control

        Assert.Equal(0, tree.NativeFocusGrabsForTest);
    }

    [Fact]
    public void MiddlePressOnAHandlelessTree_MakesNoNativeFocusGrab()
    {
        // The other non-healing path: armsPress is false for Middle, so the router's post-dispatch
        // focus block never runs at all, while OnMouseDown still executes.
        var (tree, router) = RoutedTree(Tree(out _));

        router.HandleMouseDown(MouseButton.Middle, 30, 10);

        Assert.Equal(0, tree.NativeFocusGrabsForTest);
    }

    [Fact]
    public void ReleaseInsideTheOpenRenameEditor_IsForwardedToTheField()
    {
        // The balancing half of the press forwarding: the field's drag-selection state only releases
        // if the matching mouse-up reaches it.
        var (tree, router) = RoutedTree(Tree(out var node));
        tree.BeginRename(node);

        var rect = tree.RenameHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        router.HandleMouseUp(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(1, tree.RenameEditorReleasesForTest);
    }

    [Fact]
    public void ReleaseOutsideTheOpenRenameEditor_IsNotForwardedToTheField()
    {
        // The release path must be rect-scoped exactly like the press path. It cannot rely on the hit
        // test to miss: HostedControlSlot.HitTest ends in `?? host`, so it ALWAYS resolves a target
        // and InlineEditorHost.HitTest returns null only while the host is closed. Without an
        // explicit bounds check the branch swallows every left release during a rename, wherever it
        // landed — which reads as intentional to the next implementer copying the shape.
        var (tree, router) = RoutedTree(Tree(out var node));
        tree.BeginRename(node);

        var rect = tree.RenameHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        router.HandleMouseUp(MouseButton.Left, rect.X + rect.Width / 2, rect.Bottom + 10); // the row below

        Assert.Equal(0, tree.RenameEditorReleasesForTest);
    }

    [Fact]
    public void PressInsideTheOpenRenameEditor_DoesNotArmANodeDrag()
    {
        // ArmDrag runs on the tree's own selection path; a press the editor consumed must never
        // reach it, or releasing inside the editor would drop the node on itself.
        var (tree, router) = RoutedTree(Tree(out var node));
        tree.AllowDragDrop = true;

        tree.BeginRename(node);
        var rect = tree.RenameHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        router.HandleMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2 + 20);

        Assert.False(tree.IsDraggingForTest);
        Assert.True(tree.IsRenaming);
    }
}
