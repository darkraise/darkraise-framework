using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class FileBrowserSearchDebounceTests : IDisposable
{
    private readonly List<string> _tempDirs = [];
    private readonly List<FileBrowserView> _views = [];

    public FileBrowserSearchDebounceTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        // A view that never flushed leaves a real Task.Delay pending on a background thread; disposing
        // cancels it, so it never lands a Refresh() closure — against an already-deleted temp dir — in
        // MessageLoop's static, process-wide invoke queue after this test has moved on.
        foreach (var view in _views)
            view.Dispose();
        foreach (var dir in _tempDirs)
            Directory.Delete(dir, recursive: true);
        GC.SuppressFinalize(this);
    }

    private FileBrowserView OpenView()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_debounce_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
        _views.Add(view);
        return view;
    }

    [Fact]
    public void Typing_UpdatesTheQueryImmediatelyButDoesNotRefreshPerKeystroke()
    {
        var view = OpenView();
        int before = view.RefreshCountForTest;

        view.TypeSearchForTest("r");
        view.TypeSearchForTest("re");
        view.TypeSearchForTest("rep");

        Assert.Equal("rep", view.SearchQueryForTest);
        Assert.Equal(before, view.RefreshCountForTest);
    }

    [Fact]
    public void Flush_RunsThePendingSearchExactlyOnce()
    {
        var view = OpenView();
        view.TypeSearchForTest("rep");
        int before = view.RefreshCountForTest;

        view.FlushSearchForTest();

        Assert.Equal(before + 1, view.RefreshCountForTest);
    }

    [Fact]
    public void ClearingTheQuery_RefreshesWithoutWaiting()
    {
        var view = OpenView();
        view.TypeSearchForTest("rep");
        view.FlushSearchForTest();
        int before = view.RefreshCountForTest;

        view.TypeSearchForTest("");

        Assert.Equal(before + 1, view.RefreshCountForTest);
    }

    /// <summary>Regression test for a defect in core <c>DebounceDispatcher</c>: cancelling the token
    /// passed to <c>Debounce</c> while its delay is in flight makes <c>DebounceAsync</c> throw out of
    /// the wait loop before reaching the <c>finally</c> that clears its waiting-task field, so the
    /// dispatcher is stalled — every later <c>Debounce</c> call silently returns the dead task instead
    /// of scheduling new work. A flush that interrupts a pending search must therefore discard the
    /// dispatcher along with the token, not just the token.</summary>
    [Fact]
    public void Flush_DuringAPendingSearch_ReplacesTheDispatcherSoTheNextQueueIsNotStalled()
    {
        var view = OpenView();
        view.TypeSearchForTest("r"); // queue #1 — a delay is now pending on the dispatcher
        var dispatcherBeforeFlush = view.SearchDebounceForTest;

        view.FlushSearchForTest(); // cancels queue #1's delay mid-flight

        var dispatcherAfterFlush = view.SearchDebounceForTest;
        Assert.NotSame(dispatcherBeforeFlush, dispatcherAfterFlush);

        view.TypeSearchForTest("re"); // queue #2 must land on the fresh dispatcher flush just installed,
        // not the one whose in-flight delay was just cancelled — that one can never schedule again.
        Assert.Same(dispatcherAfterFlush, view.SearchDebounceForTest);
    }

    [Fact]
    public void DisposingTheView_CancelsAPendingSearch()
    {
        var view = OpenView();
        view.TypeSearchForTest("r"); // queue #1 — schedules a pending delayed refresh

        view.Dispose();

        Assert.True(view.SearchCancellationRequestedForTest);
    }

    /// <summary>Regression test for a defect where the debounce's <c>MessageLoop.BeginInvoke(Refresh)</c>
    /// callback — posted from a thread-pool thread — could still be sitting in MessageLoop's static,
    /// process-wide invoke queue after the view that queued it was disposed (cancelling the debounce
    /// token cannot recall an already-enqueued invoke). Draining that queue post-dispose must not touch
    /// the view's <c>_list</c>/<c>_entries</c>/<c>_statusBar</c> again.</summary>
    [Fact]
    public void QueuedRefresh_AfterTheViewIsDisposed_DoesNotRunRefresh()
    {
        var view = OpenView();
        view.TypeSearchForTest("r");
        int before = view.RefreshCountForTest;
        view.Dispose();
        _views.Remove(view); // already disposed — the fixture's own Dispose() must not double-dispose it

        view.RunQueuedRefreshForTest();

        Assert.Equal(before, view.RefreshCountForTest);
    }

    [Fact]
    public void QueuedRefresh_WhileTheViewIsStillAlive_RunsRefresh()
    {
        var view = OpenView();
        view.TypeSearchForTest("r");
        int before = view.RefreshCountForTest;

        view.RunQueuedRefreshForTest();

        Assert.Equal(before + 1, view.RefreshCountForTest);
    }
}
