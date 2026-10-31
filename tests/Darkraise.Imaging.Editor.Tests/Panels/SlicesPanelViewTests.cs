using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class SlicesPanelViewTests
{
    private static Slice S(uint id, string name, int w = 64, int h = 32) => new(new SliceId(id), name, new RectI(0, 0, w, h));

    private static SliceAction A(string label, string? shortcut = null, Func<bool>? enabled = null, Action? invoke = null) =>
        new(label, shortcut, InToolbar: true, InRowMenu: true, enabled ?? (() => true), invoke ?? (() => { }));

    private sealed class Rig : IDisposable
    {
        public Rig(params Slice[] slices)
        {
            Feed.Publish([.. slices]);
            Model = new SlicesPanelViewModel(Feed, Selection, Edit);
            Attachment = SlicesPanelView.Attach(Host, Model, Actions, Zoomed.Add, Revealed.Add);
        }

        public FakeSliceFeed Feed { get; } = new();
        public SliceSelectionState Selection { get; } = new();
        public FakeLayerEditPort Edit { get; } = new();
        public SlicesPanelActions Actions { get; } = new();
        public Panel Host { get; } = new();
        public List<SliceId> Zoomed { get; } = [];
        public List<SliceId> Revealed { get; } = [];
        public SlicesPanelViewModel Model { get; }
        public SlicesPanelAttachment Attachment { get; }

        public SlicesTreeView Tree => Host.Children.OfType<SlicesTreeView>().Single();
        public TextBox Filter => Host.Children.OfType<TextBox>().Single(c => c.Name == SlicesPanelView.FilterName);
        public Label Count => Host.Children.OfType<Label>().Single(c => c.Name == SlicesPanelView.CountName);
        public Label Empty => Host.Children.OfType<Label>().Single(c => c.Name == SlicesPanelView.EmptyName);
        public WrapPanel Toolbar => Host.Children.OfType<WrapPanel>().Single(c => c.Name == SlicesPanelView.ToolbarName);
        public List<Button> Buttons => [.. Toolbar.Children.OfType<Button>()];

        public void Dispose()
        {
            Attachment.Dispose();
            Model.Dispose();
        }
    }

    [Fact]
    public void ThereIsOneRowPerSliceCarryingItsId()
    {
        using var rig = new Rig(S(1, "hat.tex"), S(2, "belt.tex"));

        Assert.Equal(["hat.tex", "belt.tex"], rig.Tree.Nodes.Select(n => n.Text));
        Assert.Equal(new SliceId(2), Assert.IsType<SliceId>(rig.Tree.Nodes[1].Tag));
        Assert.Equal("2 regions", rig.Count.Text);
    }

    [Fact]
    public void TheFilterShowsFewerRows_AndTheBoxFollowsTheModel()
    {
        using var rig = new Rig(S(1, "hat.tex"), S(2, "belt.tex"), S(3, "Hat2.tex"));

        rig.Model.Filter = "belt";

        Assert.Equal(["belt.tex"], rig.Tree.Nodes.Select(n => n.Text));
        Assert.Equal("1 of 3", rig.Count.Text);
        Assert.Equal("belt", rig.Filter.Text);
    }

    [Fact]
    public void TheSelectionMirrorsInBothDirections()
    {
        using var rig = new Rig(S(1, "a"), S(2, "b"), S(3, "c"));

        rig.Selection.Set([new SliceId(2)]);
        Assert.Equal(new SliceId(2), Assert.IsType<SliceId>(rig.Tree.SelectedNode!.Tag));

        rig.Tree.SelectedNode = rig.Tree.Nodes[0];
        Assert.Equal(new SliceId(1), Assert.Single(rig.Selection.Selected));
    }

    [Fact]
    public void DownMovesTheSelectionToTheNextSlice_AndEnterZoomsToIt()
    {
        using var rig = new Rig(S(1, "a"), S(2, "b"));
        rig.Tree.SelectedNode = rig.Tree.Nodes[0];

        rig.Tree.PressKeyForTest(0x28);
        Assert.Equal(new SliceId(2), Assert.Single(rig.Selection.Selected));

        rig.Tree.PressKeyForTest(0x0D);
        Assert.Equal(new SliceId(2), Assert.Single(rig.Zoomed));
    }

    [Fact]
    public void DownRevealsTheNewRowsSliceOnTheCanvas_ButASelectionFromTheCanvasDoesNot()
    {
        using var rig = new Rig(S(1, "a"), S(2, "b"), S(3, "c"));

        rig.Selection.Set([new SliceId(1)]);
        Assert.Empty(rig.Revealed);

        rig.Tree.PressKeyForTest(0x28);

        Assert.Equal(new SliceId(2), Assert.Single(rig.Revealed));
        Assert.Empty(rig.Zoomed);
    }

    [Fact]
    public void ShiftClickExtendsTheSelection()
    {
        using var rig = new Rig(S(1, "a"), S(2, "b"), S(3, "c"));

        rig.Tree.PressRowForTest(0);
        rig.Tree.PressRowForTest(2, shift: true);

        Assert.Equal(3, rig.Selection.Selected.Count);
    }

    [Fact]
    public void F2BeginsTheInlineRename()
    {
        using var rig = new Rig(S(1, "a"));
        rig.Tree.SelectedNode = rig.Tree.Nodes[0];

        rig.Tree.PressKeyForTest(0x71);

        Assert.True(rig.Tree.IsRenaming);
    }

    [Fact]
    public void DeleteRunsTheBuiltInRemove()
    {
        using var rig = new Rig(S(1, "a"), S(2, "b"));
        rig.Tree.SelectedNode = rig.Tree.Nodes[1];

        rig.Tree.PressKeyForTest(0x2E);

        Assert.Equal(["cmd:RemoveSlicesCommand"], rig.Edit.Log);
    }

    [Fact]
    public void AHostActionWithTheSameLabelReplacesTheBuiltInAndTakesItsKey()
    {
        using var rig = new Rig(S(1, "a"));
        int invoked = 0;
        rig.Actions.AddAction(A("Remove", "Delete", invoke: () => invoked++));
        rig.Tree.SelectedNode = rig.Tree.Nodes[0];

        rig.Tree.PressKeyForTest(0x2E);

        Assert.Equal(1, invoked);
        Assert.Empty(rig.Edit.Log);
        Assert.Equal(["Remove", "Rename"], rig.Buttons.Select(b => b.Text));
    }

    [Fact]
    public void TheToolbarListsTheHostActionsThenTheBuiltIns_AndEachButtonRunsItsAction()
    {
        using var rig = new Rig(S(1, "a"));
        int added = 0;
        rig.Actions.AddAction(A("Add from PNG…", invoke: () => added++));
        rig.Actions.AddAction(new SliceAction("Hidden", null, InToolbar: false, InRowMenu: true, () => true, () => { }));

        Assert.Equal(["Add from PNG…", "Rename", "Remove"], rig.Buttons.Select(b => b.Text));
        ControlClicks.RaiseClick(rig.Buttons[0]);
        Assert.Equal(1, added);
    }

    [Fact]
    public void ButtonsFollowTheSelectionAndTheActionsOwnPredicate()
    {
        bool allowed = false;
        using var rig = new Rig(S(1, "a"), S(2, "b"));
        rig.Actions.AddAction(A("Replace…", enabled: () => allowed && rig.Selection.Selected.Count == 1));
        Button Named(string text) => rig.Buttons.Single(b => b.Text == text);

        Assert.False(Named("Rename").Enabled);
        Assert.False(Named("Remove").Enabled);

        rig.Selection.Set([new SliceId(1)]);
        allowed = true;
        rig.Selection.Set([new SliceId(2)]);
        Assert.True(Named("Rename").Enabled);
        Assert.True(Named("Remove").Enabled);
        Assert.True(Named("Replace…").Enabled);

        rig.Selection.Set([new SliceId(1), new SliceId(2)]);
        Assert.False(Named("Rename").Enabled);
        Assert.True(Named("Remove").Enabled);
        Assert.False(Named("Replace…").Enabled);
    }

    [Fact]
    public void TheRowMenuHoldsTheRowMenuActionsWithTheirShortcuts_AndTheKeyboardMenuMatches()
    {
        using var rig = new Rig(S(1, "a"));
        rig.Actions.AddAction(new SliceAction("Toolbar only", null, InToolbar: true, InRowMenu: false, () => true, () => { }));
        rig.Tree.SelectedNode = rig.Tree.Nodes[0];

        var menu = rig.Tree.NodeContextMenu!(rig.Tree.Nodes[0])!;

        Assert.Equal(["Rename", "Remove"], menu.Items.Select(i => i.Text));
        Assert.Equal(["F2", "Delete"], menu.Items.Select(i => i.ShortcutText));
        Assert.NotNull(rig.Tree.ContextMenu);
        Assert.Equal(["Rename", "Remove"], rig.Tree.ContextMenu!.Items.Select(i => i.Text));
    }

    [Fact]
    public void WithNoSlicesTheEmptyTextShowsInsteadOfTheList_AndGoesWhenOneArrives()
    {
        using var rig = new Rig();
        Assert.True(rig.Empty.Visible);
        Assert.Equal(SlicesPanelViewModel.EmptyText, rig.Empty.Text);
        Assert.False(rig.Tree.Visible);

        rig.Feed.Publish([S(1, "a")]);

        Assert.False(rig.Empty.Visible);
        Assert.True(rig.Tree.Visible);
    }

    [Fact]
    public void ALongNameIsCutInItsMiddleKeepingItsExtension_AndTheSizeIsDrawnBesideIt()
    {
        using var rig = new Rig(S(1, "an_extremely_long_inventory_atlas_name.tex"));
        rig.Tree.Width = 140;
        rig.Tree.Height = 100;
        var ctx = new RecordingDrawingContext();

        rig.Tree.PaintForTest(ctx, new Rectangle(1, 1, 138, 98));

        Assert.Contains(
            ctx.Texts,
            t =>
                t.Value.Contains('…')
                && t.Value.StartsWith("an_", StringComparison.Ordinal)
                && t.Value.EndsWith(".tex", StringComparison.Ordinal)
        );
        Assert.Contains(ctx.Texts, t => t.Value == "64 × 32");
    }

    [Fact]
    public void BeginRenameSelectsTheRowAndOpensItsEditor()
    {
        using var rig = new Rig(S(1, "a"));
        var attachment = rig.Attachment;

        attachment.BeginRename(new SliceId(1));

        Assert.True(rig.Tree.IsRenaming);
        Assert.Equal(new SliceId(1), Assert.Single(rig.Selection.Selected));
    }

    [Fact]
    public void DisposingTheAttachmentRemovesWhatItAdded()
    {
        var rig = new Rig(S(1, "a"));

        rig.Dispose();

        Assert.Empty(rig.Host.Children);
    }

    [Fact]
    public void MergeListsTheHostFirstAndTheUnreplacedBuiltInsAfter()
    {
        var builtIns = new[] { A("Rename", "F2"), A("Remove", "Delete") };
        var hostRemove = A("remove", "Delete");

        var merged = SlicesPanelActions.Merge(builtIns, [A("Add from PNG…"), hostRemove, A("Repack…")]);

        Assert.Equal(["Add from PNG…", "remove", "Repack…", "Rename"], merged.Select(a => a.Label));
        Assert.Same(hostRemove, merged[1]);
    }

    [Fact]
    public void AddingAnActionTwiceUnderOneLabelKeepsTheLaterOne()
    {
        var actions = new SlicesPanelActions();
        int changed = 0;
        actions.Changed += () => changed++;
        actions.AddAction(A("Replace…"));
        var later = A("replace…");

        actions.AddAction(later);

        Assert.Same(later, Assert.Single(actions.HostActions));
        Assert.Equal(2, changed);
    }
}
