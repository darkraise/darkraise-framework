using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class FileBrowserDriveTests
{
    public FileBrowserDriveTests() => ThemeManager.Initialize();

    sealed class FakeDriveProbe(IReadOnlyList<string> names, Func<string, DriveFacts?> probe) : IDriveProbe
    {
        readonly ConcurrentBag<int> _threads = [];

        public IReadOnlyList<string> Names() => names;

        public DriveFacts? Probe(string name)
        {
            _threads.Add(Environment.CurrentManagedThreadId);
            return probe(name);
        }

        public int CallsOnThread(int threadId) => _threads.Count(id => id == threadId);
    }

    // Stands in for the UI thread's queue: nothing runs until the test drains it, on the test thread.
    sealed class Posted
    {
        readonly BlockingCollection<Action> _actions = [];

        public void Post(Action action) => _actions.Add(action);

        public void Run(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Assert.True(_actions.TryTake(out var action, TimeSpan.FromSeconds(5)), "a probe result was never posted");
                action();
            }
        }
    }

    [Fact]
    public void SlowDrive_DoesNotBlockOpening_AndShowsChecking()
    {
        using var gate = new ManualResetEventSlim();
        var probe = new FakeDriveProbe(
            ["C:", "Z:"],
            name => name == "Z:" ? (gate.Wait(60_000) ? new DriveFacts(true, "Net", 1, 1) : null) : new DriveFacts(true, "OS", 1, 1)
        );
        var posted = new Posted();

        var watch = Stopwatch.StartNew();
        var view = FileBrowserView.CreateForTest(probe, posted.Post);
        watch.Stop();
        try
        {
            Assert.True(watch.ElapsedMilliseconds < 5_000, $"took {watch.ElapsedMilliseconds} ms");
            Assert.Contains(view.NavRowsForTest(), row => row == "Z: — Checking…");
            Assert.Equal(0, probe.CallsOnThread(Environment.CurrentManagedThreadId));
        }
        finally
        {
            gate.Set();
        }
    }

    [Fact]
    public void ProbeResults_FillAReadyDrive_AndRemoveOneThatIsNotReady()
    {
        var probe = new FakeDriveProbe(
            [@"C:\", @"E:\", @"F:\"],
            name =>
                name switch
                {
                    @"C:\" => new DriveFacts(true, "OS", 100, 25),
                    @"E:\" => new DriveFacts(false, null, null, null),
                    _ => null,
                }
        );
        var posted = new Posted();
        var view = FileBrowserView.CreateForTest(probe, posted.Post);
        var before = view.NavPathsForTest.Count;

        posted.Run(3);

        var rows = view.NavRowsForTest();
        Assert.Contains("C: (OS)", rows);
        Assert.DoesNotContain(rows, row => row.StartsWith("E:", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, row => row.StartsWith("F:", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, row => row.EndsWith("Checking…", StringComparison.Ordinal));
        Assert.Equal(before - 2, view.NavPathsForTest.Count);
        Assert.Equal(rows.Count, view.NavPathsForTest.Count);
        Assert.Contains(@"C:\", view.NavPathsForTest);
    }

    [Fact]
    public void AResultArrivingAfterTheViewIsDisposed_ChangesNothing()
    {
        var probe = new FakeDriveProbe([@"E:\"], _ => new DriveFacts(false, null, null, null));
        var posted = new Posted();
        var view = FileBrowserView.CreateForTest(probe, posted.Post);
        var rows = view.NavRowsForTest();

        view.Dispose();
        posted.Run(1);

        Assert.Equal(rows, view.NavRowsForTest());
    }

    [Fact]
    public void ThisPcListing_NeverProbesADriveOnTheUiThread_AndListsItAsChecking()
    {
        using var gate = new ManualResetEventSlim();
        var probe = new FakeDriveProbe(["C:", "Z:"], name => name == "Z:" && !gate.Wait(60_000) ? null : new DriveFacts(true, name, 1, 1));
        var view = FileBrowserView.CreateForTest(probe, new Posted().Post);
        try
        {
            var before = probe.CallsOnThread(Environment.CurrentManagedThreadId);
            view.SeedForTest(currentDir: null, selectedIndex: -1, typedName: "");
            Assert.Equal(before, probe.CallsOnThread(Environment.CurrentManagedThreadId));
            Assert.Contains(view.EntriesForTest, entry => entry.IsDrive && entry.Name == "Z: — Checking…");
        }
        finally
        {
            gate.Set();
        }
    }

    [Fact]
    public void FolderModeWithNoQuickAccess_OpensOnThisPc_WithoutProbingOnTheUiThread()
    {
        using var gate = new ManualResetEventSlim();
        var probe = new FakeDriveProbe(["C:"], _ => gate.Wait(60_000) ? new DriveFacts(true, "OS", 1, 1) : null);
        try
        {
            var view = FileBrowserView.CreateForTest(probe, new Posted().Post, FileBrowserMode.Folder, quickAccess: []);
            Assert.Null(view.CurrentDirForTest);
            Assert.Equal(0, probe.CallsOnThread(Environment.CurrentManagedThreadId));
        }
        finally
        {
            gate.Set();
        }
    }
}
