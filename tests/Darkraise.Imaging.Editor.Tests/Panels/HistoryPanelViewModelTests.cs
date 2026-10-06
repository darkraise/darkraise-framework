using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class HistoryPanelViewModelTests
{
    [Fact]
    public void FreshDocument_ShowsTheBaseRowAsCurrent()
    {
        var feed = new FakeHistoryFeed(); // CurrentIndex == -1, the launch state
        using var vm = new HistoryPanelViewModel(feed);

        Assert.Single(vm.Rows);
        Assert.Equal(0, vm.CurrentRowIndex); // indexing Rows with the raw cursor would throw here
        Assert.True(vm.Rows[vm.CurrentRowIndex].IsCurrent);
        Assert.Null(vm.Rows[0].Id);
        Assert.True(vm.Rows[0].IsSaved); // never edited, never saved: not dirty
    }

    [Fact]
    public void Entries_AreListedAfterTheBaseRow_WithTheSavedMarker()
    {
        var feed = new FakeHistoryFeed { SavedEntryId = new HistoryEntryId(2), IsDirty = true };
        using var vm = new HistoryPanelViewModel(feed);

        feed.Publish(FakeHistoryFeed.SnapshotOf(2, "Open", "Brush Stroke", "Levels"));

        Assert.Equal(4, vm.Rows.Count);
        Assert.Equal(3, vm.CurrentRowIndex);
        Assert.Equal("Levels", vm.Rows[3].DisplayName);
        Assert.True(vm.Rows[2].IsSaved); // entry id 2 is "Brush Stroke"
        Assert.False(vm.Rows[0].IsSaved);
        // Row 3 ("Levels") is the entry the cursor actually sits on; row 2 ("Brush Stroke") is not —
        // distinct values on two entry rows, not just the synthetic base row, pin IsCurrent's assignment.
        Assert.True(vm.Rows[3].IsCurrent);
        Assert.False(vm.Rows[2].IsCurrent);
        // The saved marker is entry id 2 only: row 1 ("Open", id 1) is a second entry row where IsSaved
        // is genuinely false, so the entry-loop assignment is pinned in both directions, not True-only.
        Assert.False(vm.Rows[1].IsSaved);
    }

    [Fact]
    public void AfterABackwardJump_LaterRowsAreFuture_AndEditingWouldDiscardThem()
    {
        var feed = new FakeHistoryFeed();
        using var vm = new HistoryPanelViewModel(feed);

        feed.Publish(FakeHistoryFeed.SnapshotOf(0, "Open", "Brush Stroke", "Levels"));

        Assert.False(vm.Rows[1].IsFuture);
        Assert.True(vm.Rows[2].IsFuture);
        Assert.True(vm.Rows[3].IsFuture);
        // doc 12: the warning belongs to the next EDIT, not to the jump — jumping keeps the redo tail.
        Assert.True(vm.WouldDiscardLaterStates);
        // Row 0's two expressions genuinely disagree here (CurrentIndex == 0, no saved marker, not
        // dirty): IsCurrent is false (the cursor sits on entry 0, not the base state) while IsSaved is
        // true (nothing is dirty). A swap of the two expressions is invisible everywhere else in this
        // suite, where they happen to coincide.
        Assert.False(vm.Rows[0].IsCurrent);
        Assert.True(vm.Rows[0].IsSaved);
        // The base row's IsFuture is a hardcoded `false` literal (it can never be discarded by a jump
        // past it), but a future edit turning it into an expression needs a guard here too.
        Assert.False(vm.Rows[0].IsFuture);
    }

    [Fact]
    public void WouldDiscardLaterStates_IsFalseAtTheTail()
    {
        var feed = new FakeHistoryFeed();
        using var vm = new HistoryPanelViewModel(feed);

        feed.Publish(FakeHistoryFeed.SnapshotOf(2, "Open", "Brush Stroke", "Levels"));

        // The cursor sits on the last entry: there is no redo tail to lose, so an edit here discards
        // nothing. Asserted alongside the True case above so a hardcoded `true` cannot pass both.
        Assert.False(vm.WouldDiscardLaterStates);
    }

    [Fact]
    public async Task UndoAsyncAndRedoAsync_CallTheMatchingFeedMethod()
    {
        var feed = new FakeHistoryFeed();
        using var vm = new HistoryPanelViewModel(feed);

        await vm.UndoAsync(TestContext.Current.CancellationToken);
        await vm.RedoAsync(TestContext.Current.CancellationToken);

        // Order pins the pairing: a swapped body would record ["redo", "undo"] instead.
        Assert.Equal(["undo", "redo"], feed.Calls);
    }

    [Fact]
    public void CanUndoAndCanRedo_ReflectTheFeed_Distinctly()
    {
        var feed = new FakeHistoryFeed { CanUndo = true, CanRedo = false };
        using var vm = new HistoryPanelViewModel(feed);

        // Deliberately distinct values: a swapped property body flips both assertions, rather than
        // leaving two identical booleans that a swap could satisfy by accident.
        Assert.True(vm.CanUndo);
        Assert.False(vm.CanRedo);
    }

    [Fact]
    public void Rebuild_RaisesPropertyChanged_ForBothCanUndoAndCanRedo()
    {
        var feed = new FakeHistoryFeed();
        using var vm = new HistoryPanelViewModel(feed);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        feed.Publish(FakeHistoryFeed.SnapshotOf(0, "Open"));

        Assert.Contains(nameof(HistoryPanelViewModel.CanUndo), raised);
        Assert.Contains(nameof(HistoryPanelViewModel.CanRedo), raised);
    }

    [Fact]
    public async Task ActivatingTheBaseRow_RevertsRatherThanJumping()
    {
        var feed = new FakeHistoryFeed();
        using var vm = new HistoryPanelViewModel(feed);
        feed.Publish(FakeHistoryFeed.SnapshotOf(1, "Open", "Brush Stroke"));

        await vm.ActivateAsync(vm.Rows[0], TestContext.Current.CancellationToken);
        await vm.ActivateAsync(vm.Rows[2], TestContext.Current.CancellationToken);

        // JumpToAsync cannot address the base state: DoJump fails with UnknownHistoryEntry.
        Assert.Equal(["revert", "jump:2"], feed.Calls);
    }

    [Fact]
    public async Task AFailedJump_IsSurfaced()
    {
        var feed = new FakeHistoryFeed
        {
            Result = CommandResult.Fail(
                new CommandFailure("HistoryGroupOpen", "Cannot jump while a history group is open.")
            ),
        };
        using var vm = new HistoryPanelViewModel(feed);
        feed.Publish(FakeHistoryFeed.SnapshotOf(1, "Open", "Brush Stroke"));

        var ok = await vm.ActivateAsync(vm.Rows[1], TestContext.Current.CancellationToken);

        Assert.False(ok);
        Assert.Equal("HistoryGroupOpen", vm.LastFailure!.Code);
    }

    [Fact]
    public void Refresh_ConsumesTheEventSnapshot_WithoutReReadingTheLog()
    {
        var feed = new FakeHistoryFeed();
        using var vm = new HistoryPanelViewModel(feed);
        int readsAfterConstruction = feed.SnapshotReads;

        feed.Publish(FakeHistoryFeed.SnapshotOf(0, "Open"));
        feed.Publish(FakeHistoryFeed.SnapshotOf(1, "Open", "Levels"));

        Assert.Equal(1, readsAfterConstruction); // exactly one read to seed the panel
        Assert.Equal(readsAfterConstruction, feed.SnapshotReads); // and none per event
    }
}
