using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class HistoryPanelViewTests
{
    [Fact]
    public void AttachShowsOneRowPerHistoryStepIncludingTheBaseRow()
    {
        var host = new Panel();
        var (model, _) = NewHistoryWithTwoSteps();

        using var attachment = HistoryPanelView.Attach(host, model);
        var list = (ListBox)host.Children[0];

        // Two recorded steps plus the synthetic "Open" base row.
        Assert.Equal(3, RowCount(list));
        Assert.Equal(HistoryPanelViewModel.BaseRowName, FirstRowText(list));
    }

    [Fact]
    public async Task FutureRowsReadAsFutureAfterAnUndo()
    {
        // A step you have undone past is still listed, dimmed, because clicking it is
        // how you redo to it. If the view dropped future rows the panel would be a
        // truncated list and redo-by-click would be unreachable.
        var host = new Panel();
        var (model, feed) = NewHistoryWithTwoSteps();
        using var attachment = HistoryPanelView.Attach(host, model);
        var list = (ListBox)host.Children[0];

        await model.UndoAsync(TestContext.Current.CancellationToken);
        // FakeHistoryFeed.UndoAsync only records the call (HistoryPanelViewModelTests covers that
        // forwarding on its own) — it never mutates Snapshot or raises Changed itself; that is the
        // real HistoryLogFeed's job once the engine's undo actually runs. This Publish is what a real
        // backing log would produce as a result: the cursor moves back one step and "Step 2" becomes
        // reachable only by redo.
        feed.Publish(FakeHistoryFeed.SnapshotOf(0, "Step 1", "Step 2"));

        Assert.Equal(3, RowCount(list));
        Assert.True(model.Rows[^1].IsFuture);
        // The row the list highlights as current must be the SAME row the model just moved to.
        // HistoryPanelViewModel.Rebuild assigns Rows before CurrentRowIndex, and ObservableObject.Set
        // raises PropertyChanged synchronously, so a view that reads CurrentRowIndex from inside its own
        // Rows-changed handler reads it one publish stale.
        Assert.Equal(model.CurrentRowIndex, list.SelectedIndex);
    }

    [Fact]
    public void ForwardClicksDoNotTriggerTheDiscardWarning()
    {
        // WouldDiscardLaterStates is true purely because a redo tail exists at all, not because of
        // which row was clicked. A forward click -- the exact gesture future rows exist for, per the
        // previous test -- only ever moves toward that existing tail and can never lose any of it, so
        // it must not warn. If it did, this would call the real, blocking ThemedDialogs.Confirm (no
        // test seam exists for it), hanging this test rather than failing it cleanly -- so a clean pass
        // through to the feed is itself part of the proof that nothing warned.
        var host = new Panel();
        var (model, feed) = NewHistoryWithTwoSteps();
        using var attachment = HistoryPanelView.Attach(host, model);
        feed.Publish(FakeHistoryFeed.SnapshotOf(0, "Step 1", "Step 2")); // undo: current row is "Step 1"
        Assert.True(model.WouldDiscardLaterStates); // the condition a backward-only fix must still respect

        HistoryPanelView.ActivateForTest(attachment, index: 2); // "Step 2": forward of the current row

        Assert.Equal(["jump:2"], feed.Calls);
    }

    [Fact]
    public void DisposingTheAttachmentStopsTheViewFollowingTheModel()
    {
        // Every attachment in this shell is a subscription that outlives nothing by accident; this is
        // the test that would catch the -= being dropped. `list` is captured once, up front — Dispose()
        // removes it from host.Children (see HistoryPanelView.Dispose), so re-deriving it from
        // host.Children[0] a second time after Dispose would throw instead of proving anything.
        var host = new Panel();
        var (model, feed) = NewHistoryWithTwoSteps();
        var attachment = HistoryPanelView.Attach(host, model);
        var list = (ListBox)host.Children[0];

        // `before` is captured only after a change lands WHILE STILL ATTACHED, and asserted to have
        // actually grown. Without this, a view that never subscribed in the first place would also
        // leave the row count unchanged across Dispose() + a later publish, and the final assertion
        // below would pass for that wrong reason too (mirrors LayersPanelViewTests's equivalent test).
        RaiseAThirdStep(feed);
        var before = RowCount(list);
        Assert.Equal(4, before); // base row + 3 steps, while still attached

        attachment.Dispose();
        RaiseAThirdStep(feed); // one more change; must NOT reach the view once disposed

        Assert.Equal(before, RowCount(list));
    }

    [Fact]
    public void EveryRebuildScrollsTheCurrentStepIntoView()
    {
        var host = new Panel();
        var (model, feed) = NewHistoryWithTwoSteps();
        using var attachment = HistoryPanelView.Attach(host, model);
        int before = HistoryPanelView.ScrollRequestsForTest(attachment);

        RaiseAThirdStep(feed);

        Assert.True(HistoryPanelView.ScrollRequestsForTest(attachment) > before);
    }

    private static (HistoryPanelViewModel Model, FakeHistoryFeed Feed) NewHistoryWithTwoSteps()
    {
        var feed = new FakeHistoryFeed();
        var model = new HistoryPanelViewModel(feed);
        feed.Publish(FakeHistoryFeed.SnapshotOf(1, "Step 1", "Step 2"));
        return (model, feed);
    }

    /// <summary>
    /// Appends the next sequential step onto whatever the feed already publishes, current at the new
    /// tail: a third step against <see cref="NewHistoryWithTwoSteps"/>'s two on the first call, a
    /// fourth if called again.
    /// </summary>
    private static void RaiseAThirdStep(FakeHistoryFeed feed)
    {
        var names = feed.Snapshot.Entries.Select(e => e.DisplayName).ToArray();
        var next = names.Append($"Step {names.Length + 1}").ToArray();
        feed.Publish(FakeHistoryFeed.SnapshotOf(next.Length - 1, next));
    }

    private static int RowCount(ListBox list) => list.Items.Count;

    private static string FirstRowText(ListBox list) => list.Items[0];
}
