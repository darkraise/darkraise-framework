namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.3 Wave 0 (S1): <see cref="Control.HostSurface"/> resolves the surface a control rests
/// on from the nearest ancestor that paints one (<see cref="Control.ProvidedSurface"/>) or
/// declares one (<see cref="Control.HostSurfaceOverride"/>), defaulting to
/// <see cref="SurfaceLevel.Base"/> — with a topology-generation cache that must invalidate on
/// reparenting and on surface mutations.
/// </summary>
[Collection("ThemeManager")]
public class HostSurfaceResolutionTests
{
    public HostSurfaceResolutionTests() => ThemeManager.Initialize();

    private sealed class Probe : Control;

    [Fact]
    public void DeadEndWalk_ResolvesToBase()
    {
        Assert.Equal(SurfaceLevel.Base, new Probe().HostSurface);
    }

    [Fact]
    public void ChildOfSurfacePanel_ResolvesThatSurface()
    {
        var panel = new Panel { Surface = SurfaceLevel.Raised };
        var probe = new Probe();
        panel.Add(probe);

        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface);
    }

    [Fact]
    public void TransparentPanel_PassesThroughToNearestSurface()
    {
        var outer = new Panel { Surface = SurfaceLevel.Overlay };
        var inner = new Panel(); // Surface = None — paints nothing
        var probe = new Probe();
        outer.Add(inner);
        inner.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void CustomBackgroundColorPanel_ProvidesNothing()
    {
        // A custom color is outside the token ladder — the walk passes through; consumers that
        // need laddered steps on such a panel stamp HostSurfaceOverride instead.
        var outer = new Panel { Surface = SurfaceLevel.Raised };
        var custom = new Panel { Surface = SurfaceLevel.Overlay, BackgroundColor = new Color(10, 20, 30) };
        var probe = new Probe();
        outer.Add(custom);
        custom.Add(probe);

        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface);
    }

    [Fact]
    public void HostSurfaceOverride_OnDetachedRoot_CoversItselfAndSubtree()
    {
        // The manually-hosted-subtree seam: hosts that set OwnerWindow but never Parent
        // (DataGrid cell hosts, the find bar) stamp the hosted root.
        var root = new Panel { HostSurfaceOverride = SurfaceLevel.Overlay };
        var probe = new Probe();
        root.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, root.HostSurface);
        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void AncestorProvidedSurface_WinsOverItsOwnOverride()
    {
        // What an ancestor paints is directly behind us; its override describes only what shows
        // through when it paints nothing.
        var root = new Panel { Surface = SurfaceLevel.Raised, HostSurfaceOverride = SurfaceLevel.Overlay };
        var probe = new Probe();
        root.Add(probe);

        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface);
        Assert.Equal(SurfaceLevel.Overlay, root.HostSurface); // the root itself rests on its declared host
    }

    [Fact]
    public void WindowProvidesBase()
    {
        var window = new Window { Width = 100, Height = 100 };
        var probe = new Probe();
        window.Add(probe);

        Assert.Equal(SurfaceLevel.Base, probe.HostSurface);
    }

    [Fact]
    public void PopoverContent_ResolvesOverlay()
    {
        var popover = new Popover();
        var probe = new Probe();
        popover.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void MenuPopup_ResolvesOverlay_DespiteNullParent()
    {
        // MenuPopup is a self-painting leaf overlay: no child controls, Parent never set (it IS a
        // top-level popup), so the walk would dead-end at Base and a host-aware MenuRendering sweep
        // would step to Surface1 on SurfaceOverlay — invisible (1.035:1) — while DropdownMenu
        // (a real Popover) resolved Overlay through its parent chain. The constructor's
        // HostSurfaceOverride keeps the two menu paths agreeing under one shared renderer.
        var popup = new MenuPopup([new MenuItem { Text = "Copy" }], null);

        Assert.Null(popup.Parent);
        Assert.Equal(SurfaceLevel.Overlay, popup.HostSurface);
        Assert.Equal(ThemeManager.Current.Surface3, ThemeManager.Current.HoverStepFor(popup.HostSurface));
    }

    // ── Cache invalidation ──

    [Fact]
    public void Reparent_InvalidatesCachedResolution()
    {
        var raised = new Panel { Surface = SurfaceLevel.Raised };
        var overlay = new Panel { Surface = SurfaceLevel.Overlay };
        var probe = new Probe();
        raised.Add(probe);
        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface); // populate the cache

        raised.Detach(probe);
        overlay.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void AncestorSurfaceMutation_InvalidatesCachedResolution()
    {
        var panel = new Panel { Surface = SurfaceLevel.Raised };
        var probe = new Probe();
        panel.Add(probe);
        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface); // populate the cache

        panel.Surface = SurfaceLevel.Overlay;

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void OverrideMutation_InvalidatesCachedResolution()
    {
        var root = new Panel();
        var probe = new Probe();
        root.Add(probe);
        Assert.Equal(SurfaceLevel.Base, probe.HostSurface); // populate the cache

        root.HostSurfaceOverride = SurfaceLevel.Overlay;

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    // ── Wave 1: the six detached-host stamps (seam spec §detached hosts) ──

    private sealed class PersonRow
    {
        public string Name { get; set; } = "Ada";
    }

    private static void PaintGrid(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Darkraise.Win32UI.Layout.Rectangle(1, 1, 298, 198));
    }

    [Fact]
    public void DataGridHeaderHostedControl_ResolvesHeader()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        var probe = new Probe();
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "H",
                Flex = 1,
                ValueGetter = o => "",
                HeaderContent = probe,
            }
        );
        grid.ItemsSource = new List<object> { new PersonRow() };
        PaintGrid(grid); // SyncHeaderControls stamps on attach

        Assert.Equal(SurfaceLevel.Header, probe.HostSurface);
    }

    [Fact]
    public void DataGridCellHostedControl_IsStampedBase()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        var probe = new Probe();
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "H",
                Flex = 1,
                ValueGetter = o => "",
                CellControl = _ => probe,
            }
        );
        grid.ItemsSource = new List<object> { new PersonRow() };
        PaintGrid(grid);

        // Base equals the dead-end default, so assert the stamp itself: it pins "the grid's own
        // SurfaceBase plate" even if the walk's default ever changes.
        Assert.Equal(SurfaceLevel.Base, probe.HostSurfaceOverride);
    }

    [Fact]
    public void DataGridInlineEditor_IsStampedBase()
    {
        var people = new List<PersonRow> { new() };
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<PersonRow>("Name", p => p.Name, (p, v) => p.Name = v));
        grid.ItemsSource = people;

        grid.BeginEditForTest(0, 0);

        Assert.Equal(SurfaceLevel.Base, grid.InlineEditorForTest!.HostSurfaceOverride);
    }

    [Fact]
    public void DataGridNumberEditor_IsStampedBase()
    {
        // The Number editor (a composite NumberInput) now stamps its own HostSurfaceOverride
        // explicitly in BeginNumberEdit, same as the Text editor's explicit Base stamp in
        // BeginInlineEdit. But that explicit stamp and InlineEditorHost.Open's `??=` fallback both
        // resolve to the same Base value, so — like the dead-end-default ambiguity at
        // DataGridCellHostedControl_IsStampedBase above — this assertion alone can't tell which path
        // set it; it pins the resolved value itself: both editors must float on the SAME plate as
        // the cell they replace, attached by OwnerWindow only.
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "N",
                Flex = 1,
                Editor = EditorKind.Number,
                IsReadOnly = false,
                ValueGetter = _ => "0",
                GetEditValue = _ => 0d,
                SetValue = (_, _) => { },
            }
        );
        grid.ItemsSource = new List<PersonRow> { new() };

        grid.BeginEditForTest(0, 0);

        Assert.Equal(SurfaceLevel.Base, grid.NumberEditorForTest!.HostSurfaceOverride);
    }

    [Fact]
    public void TreeViewHostedContent_BorderlessTree_InheritsTreeHost()
    {
        // A borderless tree is transparent, so hosted rows rest on whatever the TREE rests on.
        var host = new Panel { Surface = SurfaceLevel.Overlay };
        var tree = new TreeView
        {
            Width = 200,
            Height = 200,
            ShowBorder = false,
        };
        host.Add(tree);
        var probe = new Probe();
        var node = new TreeNode { Text = "n", HostedContent = probe };
        tree.Nodes.Add(node);
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        tree.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 200, 200));
        VisualTreeRenderer.Render(tree, new RecordingDrawingContext(), 200, 200); // realizes + stamps

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void TreeViewRenameEditor_BorderedTree_IsStampedBase()
    {
        var tree = new TreeView { Width = 200, Height = 200 };
        var node = new TreeNode { Text = "n" };
        tree.Nodes.Add(node);
        tree.RefreshNodes();

        tree.BeginRename(node);

        Assert.Equal(SurfaceLevel.Base, tree.RenameBoxForTest!.HostSurfaceOverride);
    }

    [Fact]
    public void FindReplaceBar_ProvidesOverlay_ToItsChildren()
    {
        // The bar paints its own SurfaceOverlay chrome and attaches by OwnerWindow only — its
        // children must still resolve Overlay through ProvidedSurface.
        var bar = new FindReplaceBar(new CodeDisplay());
        var probe = new Probe();
        bar.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }
}
