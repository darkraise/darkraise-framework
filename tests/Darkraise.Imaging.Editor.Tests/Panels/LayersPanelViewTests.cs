using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class LayersPanelViewTests
{
    public LayersPanelViewTests() => ThemeInitializer.Initialize();

    [Fact]
    public void AttachProjectsEveryRowAsANode()
    {
        var host = new Panel();
        var (model, _) = NewPanelWithTwoLayers();

        using var attachment = LayersPanelView.Attach(host, model);

        // Two children since v0.13: the opacity/blend strip docks above the tree. The tree stays a
        // DIRECT child rather than moving inside a wrapper, which is what keeps every
        // Children.OfType<LayersTreeView>() reader — here and in four GuiVerify checks — working.
        Assert.Equal(2, host.Children.Count);
        var tree = Assert.Single(host.Children.OfType<TreeView>());
        Assert.Equal(model.Rows.Count, CountNodes(tree));
    }

    [Fact]
    public void NestsRowsUnderTheirParentByDepth()
    {
        // None of the other tests uses a Depth greater than zero, so on its own this is the only
        // thing in the suite that would fail if Rebuild ignored Depth and flat-added every row as a
        // root: node COUNT alone (AttachProjectsEveryRowAsANode) is identical either way.
        var source = new FakeLayerTreeSource();
        var model = new LayersPanelViewModel(source, new FakeLayerEditPort(), null);
        // group(1, depth 0) -> child(2, depth 1), child(3, depth 1); sibling(4, depth 0) after the group.
        source.Publish([Row(1, depth: 0, isGroup: true), Row(2, depth: 1), Row(3, depth: 1), Row(4)]);
        var host = new Panel();

        using var attachment = LayersPanelView.Attach(host, model);

        var tree = host.Children.OfType<TreeView>().Single();
        // Exactly two roots: the group and the depth-0 sibling that follows it.
        Assert.Equal(2, tree.Nodes.Count);
        var group = tree.Nodes[0];
        var sibling = tree.Nodes[1];
        Assert.Equal(new LayerId(1), group.Tag);
        Assert.Equal(new LayerId(4), sibling.Tag);

        // The group holds exactly its two depth-1 rows as children, in order; the sibling holds none.
        Assert.Equal(2, group.Children.Count);
        Assert.Equal(new LayerId(2), group.Children[0].Tag);
        Assert.Equal(new LayerId(3), group.Children[1].Tag);
        Assert.Empty(sibling.Children);
    }

    [Fact]
    public void NodesCarryTheirLayerIdAsTag()
    {
        // The Tag is how a click, a drop or a context-menu action gets back to a LayerId.
        // Without it every interaction would have to match on the display name, which is
        // neither unique nor stable across a rename.
        var host = new Panel();
        var (model, _) = NewPanelWithTwoLayers();

        using var attachment = LayersPanelView.Attach(host, model);

        var tree = host.Children.OfType<TreeView>().Single();
        Assert.All(AllNodes(tree), node => Assert.IsType<LayerId>(node.Tag));
    }

    [Fact]
    public void TheTreeAllowsMultiSelectAndDragDrop()
    {
        var host = new Panel();
        var (model, _) = NewPanelWithTwoLayers();

        using var attachment = LayersPanelView.Attach(host, model);

        var tree = host.Children.OfType<TreeView>().Single();
        Assert.Equal(TreeSelectionMode.Extended, tree.SelectionMode);
        Assert.True(tree.AllowDragDrop);
    }

    [Fact]
    public void DisposingTheAttachmentStopsTheViewFollowingTheModel()
    {
        // Every attachment in this shell is a subscription that outlives nothing by
        // accident; this is the test that would catch the -= being dropped.
        var host = new Panel();
        var (model, edit) = NewPanelWithTwoLayers();
        var attachment = LayersPanelView.Attach(host, model);
        var tree = host.Children.OfType<TreeView>().Single();

        // `before` is captured only after a change lands WHILE STILL ATTACHED, and asserted to have
        // actually grown. Without this, a view that never subscribed in the first place would also
        // leave the node count unchanged across Dispose() + a later publish, and the final assertion
        // below would pass for that wrong reason too.
        RaiseAThirdLayer(edit);
        var before = CountNodes(tree);
        Assert.Equal(3, before);

        attachment.Dispose();
        RaiseAThirdLayer(edit); // one more change; must NOT reach the tree once disposed

        Assert.Equal(before, CountNodes(tree));
    }

    // ── Selection, driven from the model rather than the tree ─────────────

    [Fact]
    public void ASelectionMadeOnTheModelMovesTheTreesHighlight()
    {
        // The Move tool's auto-select re-targets the panel through ToolContext.SelectLayer, which is
        // wired to LayersPanelViewModel.Select — a path the tree never hears about, because the view
        // only rebuilt on a ROW change. The layer the next drag moved and the row the panel drew as
        // current could therefore be different layers.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;

        fixture.Model.Select(new LayerId(2), additive: false);

        Assert.NotNull(fixture.Tree.SelectedNode);
        Assert.Equal(new LayerId(2), fixture.Tree.SelectedNode!.Tag);
        Assert.Equal([new LayerId(2)], SelectedIds(fixture.Tree));
    }

    [Fact]
    public void ASelectionMadeOnTheModelLeavesNoStaleRowFlags()
    {
        // The state half of the same defect. Rebuild copies each row's IsSelected straight onto the
        // node it builds, which the tree's own selection bookkeeping never records — and TreeView
        // clears IsSelected only on the nodes it has recorded. So a click after a model-side selection
        // cleared nothing and left BOTH rows reading selected, which is a wrong answer for anything
        // reading those flags, not just for the fill the panel paints.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        fixture.Model.Select(new LayerId(1), additive: false);
        fixture.Source.Publish([Row(1), Row(2), Row(3)]); // any row change rebuilds the nodes
        var content = Paint(fixture.Tree);

        // A plain click on the second row, the way a person would after the tool moved the selection.
        fixture.Tree.MouseDownForTest(MouseButton.Left, content.X + 4, content.Y + RowHeight + (RowHeight / 2));

        Assert.Equal([new LayerId(2)], SelectedIds(fixture.Tree));
        Assert.Equal([new LayerId(2)], fixture.Model.SelectedIds);
    }

    /// <summary>
    /// A click's Ctrl comes from the CALLER, not from the machine.
    ///
    /// <para>
    /// Until the framework grew <c>TreeView.PressNode</c>, the additive-versus-replace decision was
    /// taken from <c>GetKeyState</c> deep inside the base press path. That table is process-wide and
    /// written by real input from any process, so this file's clicks inherited whatever the desktop was
    /// holding — and this repository's own <c>SyntheticInput</c> holds Ctrl through <c>SendInput</c>,
    /// releasing it in a <c>finally</c> that an abnormal exit skips. The mitigation was
    /// <see cref="RealDesktopCollection"/>, which serialises the collision away rather than removing it.
    /// </para>
    ///
    /// <para>
    /// The plain click at the end is the arm that went red under a latched Ctrl: it must REPLACE.
    /// </para>
    /// </summary>
    [Fact]
    public void AClickTakesItsCtrlFromTheCaller_NotFromTheMachine()
    {
        var fixture = Attach(Row(1), Row(2), Row(3));
        using var attachment = fixture.Attachment;
        var content = Paint(fixture.Tree);

        int RowCentre(int index) => content.Y + (index * RowHeight) + (RowHeight / 2);

        fixture.Tree.MouseDownForTest(MouseButton.Left, content.X + 4, RowCentre(0));
        fixture.Tree.MouseDownForTest(MouseButton.Left, content.X + 4, RowCentre(2), ctrl: true);

        Assert.Equal([new LayerId(1), new LayerId(3)], SelectedIds(fixture.Tree));

        fixture.Tree.MouseDownForTest(MouseButton.Left, content.X + 4, RowCentre(1));

        Assert.Equal([new LayerId(2)], SelectedIds(fixture.Tree));
    }

    [Fact]
    public void SyncingTheTreeKeepsAMultiSelectionWhole()
    {
        // The sync runs the primary through TreeView.SelectedNode, which collapses the selection to
        // one node — so every id after the first has to be put back, and the replay the tree's own
        // SelectionChangedMulti drives must not re-enter and collapse it again.
        var fixture = Attach(Row(1), Row(2), Row(3));
        using var attachment = fixture.Attachment;

        fixture.Model.Select(new LayerId(1), additive: false);
        fixture.Model.Select(new LayerId(3), additive: true);

        Assert.Equal([new LayerId(1), new LayerId(3)], SelectedIds(fixture.Tree));
        Assert.Equal([new LayerId(1), new LayerId(3)], fixture.Model.SelectedIds);
    }

    /// <summary>Every layer whose node reads selected, in tree order.</summary>
    private static List<LayerId> SelectedIds(TreeView tree) =>
        [.. AllNodes(tree).Where(n => n.IsSelected).Select(n => (LayerId)n.Tag!)];

    // ── The visibility eye ────────────────────────────────────────────────

    [Fact]
    public void PaintPutsEachRowsVisibilityEyeAtItsOwnTrailingEdge()
    {
        // The geometry the whole gesture rests on, asserted from first principles rather than from
        // the view's own constant: a 20-square against the row's trailing edge, on the row it belongs
        // to. It trips if the eye is recorded at the row's leading edge, at a fixed row rather than
        // the painted one, at a different size, or not at all — each of which leaves a control that
        // answers a click where nothing is drawn.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;

        var content = Paint(fixture.Tree);

        var top = Assert.NotNull(fixture.Tree.VisibilityRect(new LayerId(1)));
        var below = Assert.NotNull(fixture.Tree.VisibilityRect(new LayerId(2)));

        Assert.Equal(EditorMetrics.SmallIconButton, top.Width);
        Assert.Equal(EditorMetrics.SmallIconButton, top.Height);
        // Right-anchored: hard against the content's trailing edge, give or take the tree's own
        // scrollbar gutter. A left-anchored eye would sit two hundred pixels from this.
        Assert.InRange(top.Right, content.Right - 8, content.Right);
        Assert.Equal(top.X, below.X);

        // One row apart, each inside its own band. Two rows sharing a rectangle would mean one id
        // overwrote the other and every click reached the same layer.
        Assert.Equal(RowHeight, below.Y - top.Y);
        Assert.InRange(top.Y, content.Y, content.Y + RowHeight - top.Height);
        Assert.InRange(below.Y, content.Y + RowHeight, content.Y + (2 * RowHeight) - below.Height);
    }

    [Fact]
    public void ClickingTheEyeTogglesThatRowsVisibilityAndNothingElse()
    {
        // The gesture v0.4's headline is made of. It trips if the tree stops hit-testing the eye (no
        // command reaches the port), if the click also falls through to the tree's own row handling
        // (the row would come back selected, and a drag would be armed under the pointer), or if the
        // hit-test resolves the wrong row.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        Paint(fixture.Tree);

        ClickCentre(fixture.Tree, Assert.NotNull(fixture.Tree.VisibilityRect(new LayerId(2))));

        Assert.Equal(["cmd:SetLayerPropertiesCommand"], fixture.Edit.Log);
        Assert.Empty(fixture.Model.SelectedIds);
    }

    [Fact]
    public void ClickingTheRowAwayFromTheEyeStillSelectsItAndEditsNothing()
    {
        // The other half of the same branch: consuming every press would break selection,
        // drag-reorder and the context menu's "act on what is selected". It trips if the eye's
        // rectangle grows to cover the row, or if the consumed-click return moves above the hit-test.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        var content = Paint(fixture.Tree);

        fixture.Tree.MouseDownForTest(MouseButton.Left, content.X + 4, content.Y + (RowHeight / 2));

        Assert.Equal([new LayerId(1)], fixture.Model.SelectedIds);
        Assert.Empty(fixture.Edit.Log);
    }

    [Fact]
    public void AltClickingTheEyeSolosTheLayerAsOneUndoStep()
    {
        // Alt is read from the OS key-state table, which a test cannot write, so the seam is
        // replaced. It trips if the view stops passing the modifier through: the plain toggle
        // produces one bare command and no history group, so the bracket below is the only thing
        // that distinguishes the two paths.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        fixture.Tree.IsAltDown = () => true;
        Paint(fixture.Tree);

        ClickCentre(fixture.Tree, Assert.NotNull(fixture.Tree.VisibilityRect(new LayerId(1))));

        Assert.Equal(["group:Solo Layer", "cmd:SetLayerPropertiesCommand", "endgroup"], fixture.Edit.Log);
    }

    [Fact]
    public void ARowThatLeavesTheTreeStopsAnsweringAClick()
    {
        // Each paint re-records only the rows it drew. Without the per-frame clear a rectangle would
        // outlive the row that owned it, and a click in the empty space below the list would toggle a
        // layer nobody can see. It trips if LayersTreeView stops clearing before it paints.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        Paint(fixture.Tree);
        Assert.NotNull(fixture.Tree.VisibilityRect(new LayerId(2)));

        fixture.Source.Publish([Row(1)]); // the second layer is deleted; the view rebuilds
        Paint(fixture.Tree);

        Assert.Null(fixture.Tree.VisibilityRect(new LayerId(2)));
    }

    // ── The selected row's cues ─────────────────────────────────────────────

    [Fact]
    public void TheSelectedRow_CarriesAnAccentBarAtItsLeftEdge_EvenWhileTheTreeLacksFocus()
    {
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        fixture.Model.Select(new LayerId(2), additive: false);
        var ctx = new RecordingDrawingContext();

        var content = PaintAsSet(fixture.Tree, ctx);
        fixture.Tree.PaintForegroundForTest(ctx, content);

        int barWidth = ThemeManager.Current.SpacingXs;
        var bar = Assert.Single(ctx.RoundedFills, f => f.W == barWidth && f.H > barWidth);
        Assert.Equal(content.X, (int)bar.X);
        Assert.Equal(ThemeManager.Current.Primary.Base, bar.Color);
    }

    [Fact]
    public void OnlyTheSelectedRow_DrawsTheEditTargetBox()
    {
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        fixture.Model.Select(new LayerId(2), additive: false);
        var ctx = new RecordingDrawingContext();

        PaintAsSet(fixture.Tree, ctx);

        var (layerRect, _) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(2)));
        var box = Assert.Single(ctx.Outlines, o => o.Color == ThemeManager.Current.Primary.Base);
        Assert.Equal((layerRect.X, layerRect.Y), ((int)box.X, (int)box.Y));
    }

    [Fact]
    public void AnEmptyThumbnail_ShowsACheckerboardBehindIt_AndAGlyphRowDoesNot()
    {
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        RowFor(fixture, 1).Thumbnail = new ThumbnailBitmap
        {
            Width = 2,
            Height = 2,
            Bgra = new byte[2 * 2 * 4],
            HasContent = true,
        };
        var ctx = new RecordingDrawingContext();

        PaintAsSet(fixture.Tree, ctx);

        var (withThumbnail, _) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(1)));
        var (glyphOnly, _) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(2)));
        var (baseTone, alternate) = CanvasControl.CheckerColors(ThemeManager.Current);
        bool InsideBox(RecordingDrawingContext.Fill f, Rectangle box) =>
            f.X >= box.X && f.Y >= box.Y && f.X + f.W <= box.Right && f.Y + f.H <= box.Bottom;
        Assert.Contains(ctx.Fills, f => InsideBox(f, withThumbnail) && f.Color == baseTone);
        Assert.True(ctx.Fills.Count(f => InsideBox(f, withThumbnail) && f.Color == alternate) > 1);
        Assert.DoesNotContain(ctx.Fills, f => InsideBox(f, glyphOnly) && f.Color == alternate);
    }

    // ── The mask focus squares ──────────────────────────────────────────────

    [Fact]
    public void ARowWithAMaskRecordsTwoFocusRectangles()
    {
        // Geometry and routing only — painting itself is proven on screen in Task 15. This trips if
        // the mask square is never recorded, sits before the layer square, or overlaps it.
        var fixture = Attach(Row(1, hasMask: true, maskEnabled: true));
        using var attachment = fixture.Attachment;
        Paint(fixture.Tree);

        var (layerRect, maskRect) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(1)));

        Assert.NotNull(maskRect);
        Assert.True(maskRect!.Value.X > layerRect.X); // the mask sits after the layer square
        Assert.True(maskRect.Value.X >= layerRect.Right); // and never overlaps it
    }

    [Fact]
    public void ARowWithARealMaskThumbnailStillPaintsAndRoutesTheMaskSquare()
    {
        // MaskThumbnail's setter is internal, reachable here via InternalsVisibleTo. The queue that
        // would otherwise deliver one is unwired in this version (a controller ruling, not this
        // task's concern), so this is the only way to exercise PaintLayerRow's DrawImageData branch
        // at all. It proves that branch paints into the same rectangle the placeholder branch does
        // and leaves the click routing undisturbed — the pixels themselves are Task 15's concern.
        var fixture = Attach(Row(1, hasMask: true, maskEnabled: true));
        using var attachment = fixture.Attachment;
        RowFor(fixture, 1).MaskThumbnail = new ThumbnailBitmap
        {
            Width = 2,
            Height = 2,
            Bgra = new byte[2 * 2 * 4],
            HasContent = true,
        };

        Paint(fixture.Tree);
        var (layerRect, maskRect) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(1)));
        Assert.NotNull(maskRect);
        Assert.True(maskRect!.Value.X >= layerRect.Right);

        ClickCentre(fixture.Tree, maskRect.Value);

        Assert.Equal(MaskFocus.Mask, RowFor(fixture, 1).MaskFocus);
    }

    [Fact]
    public void ARowWithoutAMaskRecordsOnlyTheLayerRectangle()
    {
        // Without this, a click past a maskless row's thumbnail could still resolve to a mask that
        // does not exist.
        var fixture = Attach(Row(1, hasMask: false));
        using var attachment = fixture.Attachment;
        Paint(fixture.Tree);

        var (_, maskRect) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(1)));

        Assert.Null(maskRect);
    }

    [Fact]
    public void ClickingTheMaskSquareFocusesTheMask()
    {
        var fixture = Attach(Row(1, hasMask: true, maskEnabled: true));
        using var attachment = fixture.Attachment;
        Paint(fixture.Tree);
        var (_, maskRect) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(1)));

        ClickCentre(fixture.Tree, maskRect!.Value);

        Assert.Equal(MaskFocus.Mask, RowFor(fixture, 1).MaskFocus);
    }

    [Fact]
    public void ClickingTheMaskSquareAlsoSelectsTheRow()
    {
        // Both, because that is what a person means by clicking a mask on an unselected row.
        var fixture = Attach(Row(1, hasMask: true, maskEnabled: true), Row(2, hasMask: true, maskEnabled: true));
        using var attachment = fixture.Attachment;
        fixture.Model.Select(new LayerId(2), additive: false);
        Paint(fixture.Tree);
        var (_, maskRect) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(1)));

        ClickCentre(fixture.Tree, maskRect!.Value);

        Assert.Contains(new LayerId(1), fixture.Model.SelectedIds);
        Assert.Equal(MaskFocus.Mask, RowFor(fixture, 1).MaskFocus);
    }

    [Fact]
    public void ClickingTheLayerSquareFocusesTheLayerAgain()
    {
        var fixture = Attach(Row(1, hasMask: true, maskEnabled: true));
        using var attachment = fixture.Attachment;
        Paint(fixture.Tree);
        fixture.Model.SetFocus(new LayerId(1), MaskFocus.Mask);
        var (layerRect, _) = Assert.NotNull(fixture.Tree.FocusRects(new LayerId(1)));

        ClickCentre(fixture.Tree, layerRect);

        Assert.Equal(MaskFocus.Layer, RowFor(fixture, 1).MaskFocus);
    }

    private static LayerRowModel RowFor(Fixture fixture, uint id) => fixture.Model.Rows.Single(r => r.Id == new LayerId(id));

    // ── The context menu ──────────────────────────────────────────────────

    [Fact]
    public void TheContextMenuCoversTheStructuralOperations()
    {
        // The list Task 4's brief asked for. It trips if a row is dropped or renamed, which is
        // exactly how the menu went missing the first time: nobody compared the delivered surface
        // against the list.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;

        var menu = ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[0]);

        Assert.Equal(
            [
                "New Layer",
                "Duplicate Layer",
                "Rename…",
                "Group Layers",
                "Ungroup Layers",
                "Clip to Layer Below",
                "Add Layer Mask",
                "Enable Layer Mask",
                "Delete Layer Mask",
                "Delete Layer",
            ],
            menu.Items.Where(i => !i.IsSeparator).Select(i => i.Text)
        );
    }

    [Fact]
    public void TheMaskRowsFollowTheFirstSelectedRowsMaskStateNotItsAbsence()
    {
        // HasMask decides Add's enablement, and must be checked before MaskEnabled (LayerPorts.cs):
        // a row with no mask still carries MaskEnabled == false, which is not "a disabled mask" — it
        // means there is nothing to enable, disable, or delete. Single-selecting the clicked row each
        // time mirrors a real right-click on a node OUTSIDE the current selection, which collapses the
        // selection onto it (TreeView.OnMouseDown) — the ordinary case these rows are built for.
        var fixture = Attach(Row(1, hasMask: false), Row(2, hasMask: true, maskEnabled: true));
        using var attachment = fixture.Attachment;

        fixture.Model.Select(new LayerId(1), additive: false);
        var withoutMask = ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[0]);
        Assert.True(Item(withoutMask, "Add Layer Mask").IsEnabled);
        Assert.False(Item(withoutMask, "Delete Layer Mask").IsEnabled);

        fixture.Model.Select(new LayerId(2), additive: false);
        var withMask = ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[1]);
        Assert.False(Item(withMask, "Add Layer Mask").IsEnabled);
        Assert.True(Item(withMask, "Delete Layer Mask").IsEnabled);
    }

    [Fact]
    public void TheEnableDisableRowsLabelAndEnablementFollowMaskEnabled()
    {
        // A row with no mask at all must not be mistaken for one whose mask is merely disabled: both
        // read MaskEnabled == false, so only HasMask tells them apart (LayerPorts.cs). Each row is
        // single-selected before its own check, matching a real right-click on a node outside the
        // current selection.
        var fixture = Attach(
            Row(1, hasMask: false),
            Row(2, hasMask: true, maskEnabled: false),
            Row(3, hasMask: true, maskEnabled: true)
        );
        using var attachment = fixture.Attachment;

        fixture.Model.Select(new LayerId(1), additive: false);
        var noMask = ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[0]);
        Assert.Equal("Enable Layer Mask", Item(noMask, "Enable Layer Mask").Text);
        Assert.False(Item(noMask, "Enable Layer Mask").IsEnabled);

        fixture.Model.Select(new LayerId(2), additive: false);
        var disabledMask = ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[1]);
        Assert.Equal("Enable Layer Mask", Item(disabledMask, "Enable Layer Mask").Text);
        Assert.True(Item(disabledMask, "Enable Layer Mask").IsEnabled);

        fixture.Model.Select(new LayerId(3), additive: false);
        var enabledMask = ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[2]);
        Assert.Equal("Disable Layer Mask", Item(enabledMask, "Disable Layer Mask").Text);
        Assert.True(Item(enabledMask, "Disable Layer Mask").IsEnabled);
    }

    [Fact]
    public void TheEnableDisableRowMatchesTheFirstSelectedRowNotTheClickedOne()
    {
        // The repro this fix closes: right-clicking a node that is already PART OF a multi-selection
        // does not collapse the selection (TreeView.OnMouseDown selects only when the hit node is
        // OUTSIDE the current selection), so the clicked row and the first-selected row can differ.
        // ToggleMaskEnabledAsync reads _selected[0] for its toggle direction and applies it to every
        // selected row (LayersPanelViewModel.ToggleMaskStateAsync) — so the label must read the same
        // row the action reads, not whichever row happens to be under the pointer.
        var fixture = Attach(
            Row(1, hasMask: true, maskEnabled: true), // first selected: mask ENABLED
            Row(2, hasMask: true, maskEnabled: false) // clicked, already in the selection: mask DISABLED
        );
        using var attachment = fixture.Attachment;
        fixture.Model.Select(new LayerId(1), additive: false);
        fixture.Model.Select(new LayerId(2), additive: true);

        // Right-clicking row 2 while it is already part of the selection must not disturb it.
        var menu = ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[1]);
        Assert.Equal([new LayerId(1), new LayerId(2)], fixture.Model.SelectedIds);

        // Row 1 (first selected) has its mask enabled, so the row must offer to DISABLE — matching
        // what ToggleMaskEnabledAsync will actually do to every selected layer.
        var toggle = Item(menu, "Disable Layer Mask");
        Assert.True(toggle.IsEnabled);

        toggle.Command!.Execute(null);

        Assert.Equal(
            ["group:Toggle Layer Mask", "cmd:SetLayerMaskStateCommand", "cmd:SetLayerMaskStateCommand", "endgroup"],
            fixture.Edit.Log
        );
    }

    [Fact]
    public void ContextMenuRowsThatNeedASelectionAreDisabledWithoutOne()
    {
        // Rows stay present and grey rather than vanishing, so the menu keeps its shape between two
        // right-clicks. It trips if the enabled flags are hard-coded true, or read the wrong side of
        // the selection. New Layer and Rename are asserted alongside precisely because they must NOT
        // move: a menu where everything greys together is no more useful than one where nothing does.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        var node = fixture.Tree.Nodes[0];

        var without = ContextMenuFor(fixture.Tree, node);
        Assert.False(Item(without, "Duplicate Layer").IsEnabled);
        Assert.False(Item(without, "Delete Layer").IsEnabled);
        Assert.False(Item(without, "Group Layers").IsEnabled);
        Assert.False(Item(without, "Clip to Layer Below").IsEnabled);
        Assert.True(Item(without, "New Layer").IsEnabled);
        Assert.True(Item(without, "Rename…").IsEnabled);

        fixture.Model.Select(new LayerId(1), additive: false);
        var with = ContextMenuFor(fixture.Tree, node);
        Assert.True(Item(with, "Duplicate Layer").IsEnabled);
        Assert.True(Item(with, "Delete Layer").IsEnabled);
        Assert.True(Item(with, "Group Layers").IsEnabled);
        Assert.True(Item(with, "Clip to Layer Below").IsEnabled);
    }

    [Fact]
    public void UngroupIsOfferedOnlyOnAGroupRow()
    {
        // Ungroup names one group rather than acting on a set, so it follows the CLICKED row and not
        // the selection. It trips if it is wired to the selection like its neighbours, or offered on
        // every row — where the engine would reject it and the user would learn to distrust the menu.
        var fixture = Attach(Row(1, isGroup: true), Row(2, depth: 1));
        using var attachment = fixture.Attachment;
        var group = fixture.Tree.Nodes[0];

        Assert.True(Item(ContextMenuFor(fixture.Tree, group), "Ungroup Layers").IsEnabled);
        Assert.False(Item(ContextMenuFor(fixture.Tree, group.Children[0]), "Ungroup Layers").IsEnabled);
    }

    [Theory]
    [InlineData("New Layer", "cmd:AddEmptyLayerCommand")]
    [InlineData("Duplicate Layer", "cmd:DuplicateLayersCommand")]
    [InlineData("Group Layers", "cmd:GroupLayersCommand")]
    [InlineData("Ungroup Layers", "cmd:UngroupCommand")]
    [InlineData("Delete Layer", "cmd:DeleteLayersCommand")]
    public void EveryContextMenuRowRunsItsOwnEngineCommand(string text, string expected)
    {
        // The routing, one row at a time: each reaches LayersPanelViewModel and through it a distinct
        // engine command. It trips if two rows are wired to the same operation — a copy-paste slip no
        // enabled-state test would notice, because both rows would still enable correctly.
        var fixture = Attach(Row(1, isGroup: true), Row(2, depth: 1));
        using var attachment = fixture.Attachment;
        fixture.Model.Select(new LayerId(1), additive: false);

        var row = Item(ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[0]), text);
        Assert.True(row.IsEnabled, $"'{text}' is disabled, so this would assert nothing about its routing");
        Assert.NotNull(row.Command);
        row.Command!.Execute(null);

        Assert.Equal([expected], fixture.Edit.Log);
    }

    [Fact]
    public void TheClipToBelowRowRunsThroughOneHistoryGroup()
    {
        // Its own test rather than a row in the theory above: unlike every other structural row, this
        // one brackets its command in an undo group (LayersPanelViewModel.ToggleClipToBelowAsync), so
        // the plain "[expected]" shape the theory asserts does not fit it.
        var fixture = Attach(Row(1, isGroup: true), Row(2, depth: 1));
        using var attachment = fixture.Attachment;
        fixture.Model.Select(new LayerId(1), additive: false);

        var row = Item(ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[0]), "Clip to Layer Below");
        Assert.True(row.IsEnabled);
        Assert.NotNull(row.Command);
        row.Command!.Execute(null);

        Assert.Equal(["group:Clip to Layer Below", "cmd:SetClippingCommand", "endgroup"], fixture.Edit.Log);
    }

    [Fact]
    public void TheRenameRowOpensTheInlineEditorOverTheClickedRow()
    {
        // Rename runs through the framework's own inline editor, so this is the reachable half: the
        // row opens it over the row that was clicked. Committing it is not reachable here — the
        // editor's text is internal to Darkraise.Win32UI and no public API can type into it. It trips
        // if the row stops calling BeginRename, which is how it would silently do nothing.
        var fixture = Attach(Row(1), Row(2));
        using var attachment = fixture.Attachment;
        Assert.False(fixture.Tree.IsRenaming);

        var row = Item(ContextMenuFor(fixture.Tree, fixture.Tree.Nodes[1]), "Rename…");
        Assert.NotNull(row.Command);
        row.Command!.Execute(null);

        Assert.True(fixture.Tree.IsRenaming);
        Assert.NotNull(fixture.Tree.SelectedNode);
        Assert.Equal(new LayerId(2), fixture.Tree.SelectedNode!.Tag);
    }

    [Fact]
    public void DisposingTheAttachmentStopsTheTreeReachingTheViewModel()
    {
        // The gesture wiring is three properties and an event, none of which the tree drops on its
        // own. It trips if any property is left set: a disposed attachment whose tree still drives
        // its view-model is the leak every other subscription here is written to avoid.
        var fixture = Attach(Row(1), Row(2));

        fixture.Attachment.Dispose();

        Assert.Null(fixture.Tree.VisibilityClicked);
        Assert.Null(fixture.Tree.FocusClicked);
        Assert.Null(fixture.Tree.NodeContextMenu);
    }

    // ── Fixtures ──────────────────────────────────────────────────────────

    /// <summary>Pinned so the row bands above are arithmetic rather than whatever the theme says.</summary>
    private const int RowHeight = EditorMetrics.LayerRowMedium;

    private sealed record Fixture(
        LayersPanelViewModel Model,
        FakeLayerTreeSource Source,
        FakeLayerEditPort Edit,
        LayersTreeView Tree,
        IDisposable Attachment
    );

    private static Fixture Attach(params LayerRowInfo[] rows)
    {
        var source = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        var model = new LayersPanelViewModel(source, edit, null);
        source.Publish([.. rows]);
        var host = new Panel();
        var attachment = LayersPanelView.Attach(host, model);
        return new Fixture(model, source, edit, host.Children.OfType<LayersTreeView>().Single(), attachment);
    }

    /// <summary>
    /// FR-UI-05's effect badge. <c>LayerRowInfo.HasEffects</c> has been computed for every row since
    /// v0.7b and rendered nowhere, so a layer carrying effects looked exactly like one that did not.
    /// </summary>
    [Fact]
    public void ARowWithEffects_DrawsABadge_AndOneWithoutDoesNot()
    {
        var fixture = Attach(RowWith(1u, effects: 2), RowWith(2u, effects: 0));
        Paint(fixture.Tree);

        Assert.NotNull(fixture.Tree.EffectBadgeRect(new LayerId(1u)));
        Assert.Null(fixture.Tree.EffectBadgeRect(new LayerId(2u)));
    }

    /// <summary>
    /// The badge joins the same right-to-left run as the lock and the eye, so with both present it
    /// sits to the LEFT of the lock rather than on top of it.
    /// </summary>
    [Fact]
    public void TheBadgeSitsLeftOfTheLock_WhenBothArePresent()
    {
        var fixture = Attach(RowWith(1u, effects: 1, locks: LayerLocks.Pixels));
        Paint(fixture.Tree);

        var badge = Assert.NotNull(fixture.Tree.EffectBadgeRect(new LayerId(1u)));
        var eye = Assert.NotNull(fixture.Tree.VisibilityRect(new LayerId(1u)));
        Assert.True(badge.X < eye.X, $"the badge at x={badge.X} must sit left of the eye at x={eye.X}");
    }

    private static LayerRowInfo RowWith(uint id, int effects, LayerLocks locks = LayerLocks.None) =>
        new(new LayerId(id), new LayerId(0u), 0, $"layer {id}", true, 1f, BlendMode.Normal, locks, false, false, effects, false);

    /// <summary>
    /// Runs the tree's REAL paint over a context that draws nothing, which is the only thing that
    /// computes where the row template put the eye. The content rectangle mirrors what the framework's
    /// renderer passes — inset by the tree's one-pixel border — so the assertions above exercise that
    /// offset rather than assuming an origin at (0,0).
    /// </summary>
    private static Rectangle Paint(LayersTreeView tree)
    {
        tree.NodeHeight = RowHeight;
        tree.Width = 240;
        tree.Height = 200;
        var content = new Rectangle(1, 1, tree.Width - 2, tree.Height - 2);
        using var ctx = new HeadlessDrawingContext();
        tree.PaintForTest(ctx, content);
        return content;
    }

    private static void ClickCentre(LayersTreeView tree, Rectangle rect) =>
        tree.MouseDownForTest(MouseButton.Left, rect.X + (rect.Width / 2), rect.Y + (rect.Height / 2));

    private static ContextMenu ContextMenuFor(LayersTreeView tree, TreeNode node)
    {
        Assert.NotNull(tree.NodeContextMenu);
        var menu = tree.NodeContextMenu!(node);
        Assert.NotNull(menu);
        return menu!;
    }

    private static MenuItem Item(ContextMenu menu, string text) => menu.Items.Single(i => i.Text == text);

    private static LayerRowInfo Row(
        uint id,
        int depth = 0,
        bool isGroup = false,
        bool hasMask = false,
        bool maskEnabled = false
    ) =>
        new(
            new LayerId(id),
            LayerId.Root,
            depth,
            $"layer {id}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            hasMask,
            false,
            0,
            isGroup,
            MaskEnabled: maskEnabled
        );

    private static (LayersPanelViewModel Model, FakeLayerTreeSource Tree) NewPanelWithTwoLayers()
    {
        var tree = new FakeLayerTreeSource();
        var model = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);
        return (model, tree);
    }

    /// <summary>
    /// Appends the next sequential layer onto whatever the source already publishes: a third layer
    /// against <see cref="NewPanelWithTwoLayers"/>'s two on the first call, a fourth if called again.
    /// </summary>
    private static void RaiseAThirdLayer(FakeLayerTreeSource tree) =>
        tree.Publish([.. tree.Rows, Row((uint)(tree.Rows.Length + 1))]);

    private static int CountNodes(TreeView tree) => AllNodes(tree).Count();

    private static IEnumerable<TreeNode> AllNodes(TreeView tree) => tree.Nodes.SelectMany(Flatten);

    private static IEnumerable<TreeNode> Flatten(TreeNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        foreach (var descendant in Flatten(child))
            yield return descendant;
    }

    // ── Row sizes, glyphs and the second line (spec §6.3) ─────────────────

    private static LayerRowInfo Styled(
        uint id,
        uint parent = 0,
        int depth = 0,
        bool isVisible = true,
        float opacity = 1f,
        BlendMode blend = BlendMode.Normal,
        bool isGroup = false,
        bool hasMask = false,
        bool clips = false,
        bool linked = false
    ) =>
        new(
            new LayerId(id),
            parent == 0 ? LayerId.Root : new LayerId(parent),
            depth,
            $"layer {id}",
            isVisible,
            opacity,
            blend,
            LayerLocks.None,
            hasMask,
            clips,
            0,
            isGroup,
            MaskEnabled: hasMask,
            MaskLinked: linked
        );

    private sealed record Sized(LayersTreeView Tree, IDisposable Attachment, Panel Host) : IDisposable
    {
        public void Dispose() => Attachment.Dispose();
    }

    private static Sized AttachSized(LayerThumbnailSize size, Action<LayerThumbnailSize>? choose, params LayerRowInfo[] rows)
    {
        var source = new FakeLayerTreeSource();
        var model = new LayersPanelViewModel(source, new FakeLayerEditPort(), null);
        source.Publish([.. rows]);
        var host = new Panel();
        var attachment = LayersPanelView.Attach(host, model, null, size, choose);
        return new Sized(host.Children.OfType<LayersTreeView>().Single(), attachment, host);
    }

    // Paints at whatever row height the attachment set, unlike Paint above, which pins RowHeight.
    private static Rectangle PaintAsSet(LayersTreeView tree, IDrawingContext ctx)
    {
        tree.Width = 260;
        tree.Height = 300;
        var content = new Rectangle(1, 1, tree.Width - 2, tree.Height - 2);
        tree.PaintForTest(ctx, content);
        return content;
    }

    [Theory]
    [InlineData(LayerThumbnailSize.Small, EditorMetrics.LayerRowSmall, EditorMetrics.ThumbSmallW, EditorMetrics.ThumbSmallH)]
    [InlineData(LayerThumbnailSize.Medium, EditorMetrics.LayerRowMedium, EditorMetrics.ThumbMediumW, EditorMetrics.ThumbMediumH)]
    [InlineData(LayerThumbnailSize.Large, EditorMetrics.LayerRowLarge, EditorMetrics.ThumbLargeW, EditorMetrics.ThumbLargeH)]
    public void EachSizeSetsTheRowHeightAndTheThumbnailBoxes(LayerThumbnailSize size, int rowHeight, int boxWidth, int boxHeight)
    {
        using var sized = AttachSized(size, null, Styled(1, hasMask: true));
        using var ctx = new HeadlessDrawingContext();

        PaintAsSet(sized.Tree, ctx);

        Assert.Equal(rowHeight, LayersPanelView.NodeHeightForTest(sized.Host));
        var (layer, mask) = Assert.NotNull(sized.Tree.FocusRects(new LayerId(1)));
        Assert.Equal((boxWidth, boxHeight), (layer.Width, layer.Height));
        Assert.Equal((boxWidth, boxHeight), (mask!.Value.Width, mask.Value.Height));
    }

    [Fact]
    public void ChangingTheSize_ChangesTheRowsInPlace()
    {
        using var sized = AttachSized(LayerThumbnailSize.Medium, null, Styled(1));

        LayersPanelView.SetThumbnailSize(sized.Attachment, LayerThumbnailSize.Large);

        Assert.Equal(EditorMetrics.LayerRowLarge, LayersPanelView.NodeHeightForTest(sized.Host));
        Assert.Same(sized.Tree, sized.Host.Children.OfType<LayersTreeView>().Single());
    }

    [Fact]
    public void AClippedRow_DrawsItsArrowBeforeItsThumbnail()
    {
        using var sized = AttachSized(LayerThumbnailSize.Medium, null, Styled(1, clips: true), Styled(2));
        using var ctx = new HeadlessDrawingContext();

        PaintAsSet(sized.Tree, ctx);

        var arrow = Assert.NotNull(LayersPanelView.ClipArrowRectForTest(sized.Attachment, new LayerId(1)));
        var clipped = Assert.NotNull(sized.Tree.FocusRects(new LayerId(1))).Layer;
        var plain = Assert.NotNull(sized.Tree.FocusRects(new LayerId(2))).Layer;
        Assert.True(arrow.Right <= clipped.X, "the arrow sits before the thumbnail");
        Assert.True(clipped.X > plain.X, "a clipped row's thumbnail moves right of the arrow");
        Assert.Null(LayersPanelView.ClipArrowRectForTest(sized.Attachment, new LayerId(2)));
    }

    [Fact]
    public void ALinkedMask_DrawsTheLinkBetweenTheTwoBoxes_AndAnUnlinkedOneDoesNot()
    {
        using var sized = AttachSized(
            LayerThumbnailSize.Medium,
            null,
            Styled(1, hasMask: true, linked: true),
            Styled(2, hasMask: true, linked: false)
        );
        using var ctx = new HeadlessDrawingContext();

        PaintAsSet(sized.Tree, ctx);

        var link = Assert.NotNull(LayersPanelView.LinkGlyphRectForTest(sized.Attachment, new LayerId(1)));
        var (layer, mask) = Assert.NotNull(sized.Tree.FocusRects(new LayerId(1)));
        Assert.True(link.X >= layer.Right && link.Right <= mask!.Value.X);
        Assert.Null(LayersPanelView.LinkGlyphRectForTest(sized.Attachment, new LayerId(2)));
    }

    [Fact]
    public void TheSecondLineNamesBlendAndOpacity_HiddenLayers_AndGroups()
    {
        using var sized = AttachSized(
            LayerThumbnailSize.Medium,
            null,
            Styled(1, opacity: 0.4f, blend: BlendMode.Multiply),
            Styled(2, isVisible: false),
            Styled(3, isGroup: true),
            Styled(4, parent: 3, depth: 1),
            Styled(5, parent: 3, depth: 1)
        );
        var ctx = new RecordingDrawingContext();

        PaintAsSet(sized.Tree, ctx);

        var texts = ctx.Texts.Select(t => t.Value).ToList();
        Assert.Contains("Multiply · 40%", texts);
        Assert.Contains("Normal · 100% · hidden", texts);
        Assert.Contains("Group · 2 layers", texts);
    }

    [Theory]
    [InlineData(LayerThumbnailSize.Small)]
    [InlineData(LayerThumbnailSize.Medium)]
    public void TheNameEndsInAnEllipsis_WhereItDoesNotFit(LayerThumbnailSize size)
    {
        using var sized = AttachSized(size, null, Styled(1));
        var ctx = new RecordingDrawingContext();

        PaintAsSet(sized.Tree, ctx);

        Assert.Contains("layer 1", ctx.TrimmedTexts);
    }

    [Fact]
    public void SmallRowsHaveOnlyTheName()
    {
        using var sized = AttachSized(LayerThumbnailSize.Small, null, Styled(1, opacity: 0.4f, blend: BlendMode.Multiply));
        var ctx = new RecordingDrawingContext();

        PaintAsSet(sized.Tree, ctx);

        Assert.Contains(ctx.Texts, t => t.Value == "layer 1");
        Assert.DoesNotContain(ctx.Texts, t => t.Value == "Multiply · 40%");
    }

    [Fact]
    public void TheContextMenuOffersTheThreeSizes_WithTheCurrentOneChecked()
    {
        var chosen = new List<LayerThumbnailSize>();
        using var sized = AttachSized(LayerThumbnailSize.Medium, chosen.Add, Styled(1));

        var menu = ContextMenuFor(sized.Tree, sized.Tree.Nodes[0]);

        var rows = menu.Items.Where(i => i.Text.EndsWith(" Thumbnails", StringComparison.Ordinal)).ToList();
        Assert.Equal(["Small Thumbnails", "Medium Thumbnails", "Large Thumbnails"], rows.Select(r => r.Text));
        Assert.Equal([false, true, false], rows.Select(r => r.IsChecked));
        rows[2].Command!.Execute(null);
        Assert.Equal([LayerThumbnailSize.Large], chosen);
    }

    [Fact]
    public void WithoutAChooser_TheMenuHasNoSizeRows()
    {
        using var sized = AttachSized(LayerThumbnailSize.Medium, null, Styled(1));

        Assert.DoesNotContain(
            ContextMenuFor(sized.Tree, sized.Tree.Nodes[0]).Items,
            i => i.Text.EndsWith(" Thumbnails", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void TheDraggedRowsSlotPaintsDimmed_AndTheLiftedCopyDoesNot()
    {
        using var sized = AttachSized(LayerThumbnailSize.Medium, null, Styled(1), Styled(2));
        using (var warm = new HeadlessDrawingContext())
            PaintAsSet(sized.Tree, warm);
        sized.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        sized.Tree.MouseMoveForTest(120, 46);
        var content = new Rectangle(1, 1, sized.Tree.Width - 2, sized.Tree.Height - 2);

        var slotPass = new RecordingDrawingContext();
        sized.Tree.PaintForTest(slotPass, content);
        var liftedPass = new RecordingDrawingContext();
        sized.Tree.PaintForegroundForTest(liftedPass, content);

        Assert.Equal([LayersTreeView.DraggedSlotOpacity], slotPass.OpacityPushes);
        Assert.Equal(0, slotPass.OpenOpacityLayers);
        Assert.Contains("layer 1", slotPass.DimmedTexts);
        Assert.DoesNotContain("layer 2", slotPass.DimmedTexts);
        Assert.Empty(liftedPass.OpacityPushes);
        Assert.Contains(liftedPass.Texts, t => t.Value == "layer 1");
    }
}
