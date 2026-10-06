using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Export;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>
/// S7-13 (FR-UI-16): ExportAsViewModel.ExportAsync already accepts an IProgress&lt;OperationProgress&gt;
/// and a CancellationToken (added ahead of a dialog host that does not exist yet — D1). These tests lock
/// that the seam actually works when an OperationTracker drives it: nothing in src/ constructs this
/// view-model today (see its own constructor comment), so this is coverage of the seam's correctness,
/// not a claim that export is wired into the running app.
/// </summary>
public sealed class ExportAsViewModelOperationTrackerTests
{
    private sealed class ManualTime : TimeProvider
    {
        private readonly DateTimeOffset _now = new(2026, 8, 8, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private static readonly Action<Action> Inline = action => action();

    [Fact]
    public async Task ExportAsync_ReportsProgress_ThroughTheTracker()
    {
        var tracker = new OperationTracker(new ManualTime(), Inline);
        var port = new FakeExportPort();
        using var vm = new ExportAsViewModel(port, canvasPixels: 1_000_000);
        port.ExportBehavior = (path, settings, progress, ct) =>
        {
            progress?.Report(new OperationProgress(0.4, "Encoding"));
            return Task.FromResult(new ExportResult([]));
        };

        using var scope = tracker.Begin("Export", longRunning: true);
        var running = Assert.Single(tracker.Running);

        bool ok = await vm.ExportAsync(
            "out.png",
            scope.Progress,
            TestContext.Current.CancellationToken
        );

        Assert.True(ok);
        Assert.Equal(0.4, running.Fraction);
        Assert.Equal("Encoding", running.Phase);
    }

    [Fact]
    public async Task ExportAsync_CancelledThroughTheTracker_ReachesTheEngineCall()
    {
        var tracker = new OperationTracker(new ManualTime(), Inline);
        var port = new FakeExportPort();
        using var vm = new ExportAsViewModel(port, canvasPixels: 1_000_000);
        using var cts = new CancellationTokenSource();

        using var scope = tracker.Begin("Export", cts, longRunning: true);
        var running = Assert.Single(tracker.Running);

        port.ExportBehavior = (path, settings, progress, ct) =>
        {
            running.Cancel(); // through the tracker, never cts.Cancel() directly
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new ExportResult([]));
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            vm.ExportAsync("out.png", scope.Progress, cts.Token)
        );

        Assert.True(cts.IsCancellationRequested);
    }
}
