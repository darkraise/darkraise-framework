using Darkraise.Imaging.Documents;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §7.5: the background-progress line, capsule and status cell follow OperationTracker.Running.</summary>
public sealed class OperationProgressViewTests
{
    private static OperationTracker NewTracker() => new(TimeProvider.System, action => action(), (_, _) => { });

    [Fact]
    public void NothingIsShown_WhileNoOperationRuns()
    {
        var tracker = NewTracker();
        var overlay = new OperationProgressOverlay(tracker);
        var cell = new OperationProgressStatusCell(tracker);

        Assert.False(overlay.Visible);
        Assert.False(cell.Visible);
        Assert.Null(overlay.Shown);
    }

    [Fact]
    public void ALongOperation_ShowsItsName_AndFollowsItsFraction()
    {
        var tracker = NewTracker();
        var overlay = new OperationProgressOverlay(tracker);
        var cell = new OperationProgressStatusCell(tracker);
        using var cts = new CancellationTokenSource();
        using var scope = tracker.Begin("Export", cts, longRunning: true);

        Assert.True(overlay.Visible);
        Assert.True(cell.Visible);
        Assert.Equal("Export", overlay.NameText);
        Assert.Equal("Export", cell.NameText);
        Assert.Equal("", overlay.PercentText);
        Assert.Null(overlay.Fraction);

        scope.Report(new OperationProgress(0.42, "Encoding"));

        Assert.Equal("42%", overlay.PercentText);
        Assert.Equal("42%", cell.PercentText);
        Assert.Equal(0.42, overlay.Fraction);
        Assert.Equal(0.42, cell.Bar.Fraction);
    }

    [Fact]
    public void TheLine_IsTheFractionOfTheWidth_AndTheWholeWidthWhileTheFractionIsUnknown()
    {
        Assert.Equal(250f, OperationProgressSource.FilledWidth(0.25, 1000f));
        Assert.Equal(1000f, OperationProgressSource.FilledWidth(1.4, 1000f));
        Assert.Equal(0f, OperationProgressSource.FilledWidth(-0.2, 1000f));
        Assert.Equal(1000f, OperationProgressSource.FilledWidth(null, 1000f));
    }

    [Fact]
    public void Cancel_ReachesTheRunningOperation()
    {
        var tracker = NewTracker();
        var overlay = new OperationProgressOverlay(tracker);
        var cell = new OperationProgressStatusCell(tracker);
        using var cts = new CancellationTokenSource();
        using var scope = tracker.Begin("Export", cts, longRunning: true);

        Assert.True(overlay.CancelButton.Visible);
        overlay.CancelButton.Command!.Execute(null);

        Assert.True(cts.IsCancellationRequested);
        Assert.True(cell.CancelButton.Visible);
    }

    [Fact]
    public void AnOperationThatCannotBeCancelled_ShowsNoCancelButton()
    {
        var tracker = NewTracker();
        var overlay = new OperationProgressOverlay(tracker);
        using var scope = tracker.Begin("Open", cancel: null, longRunning: true);

        Assert.True(overlay.Visible);
        Assert.False(overlay.CancelButton.Visible);
    }

    [Fact]
    public void TheNewestOperationIsShown_AndTheOlderOneComesBackWhenItEnds()
    {
        var tracker = NewTracker();
        var overlay = new OperationProgressOverlay(tracker);
        using var first = tracker.Begin("Open", cancel: null, longRunning: true);
        var second = tracker.Begin("Export", cancel: null, longRunning: true);

        Assert.Equal("Export", overlay.NameText);

        second.Dispose();

        Assert.Equal("Open", overlay.NameText);
    }

    [Fact]
    public void Completion_HidesBothPieces()
    {
        var tracker = NewTracker();
        var overlay = new OperationProgressOverlay(tracker);
        var cell = new OperationProgressStatusCell(tracker);
        var scope = tracker.Begin("Export", cancel: null, longRunning: true);

        scope.Dispose();

        Assert.False(overlay.Visible);
        Assert.False(cell.Visible);
    }

    [Fact]
    public void Detach_StopsFollowingTheTracker()
    {
        var tracker = NewTracker();
        var overlay = new OperationProgressOverlay(tracker);

        overlay.Detach();
        using var scope = tracker.Begin("Export", cancel: null, longRunning: true);

        Assert.False(overlay.Visible);
    }

    [Fact]
    public void OnlyTheCancelButtonTakesAPress()
    {
        var overlay = new OperationProgressOverlay(NewTracker());

        Assert.False(overlay.IsHitTestVisible);
        Assert.False(overlay.Capsule.IsHitTestVisible);
        Assert.All(overlay.Capsule.Children.Where(c => c is Label), c => Assert.False(c.IsHitTestVisible));
        Assert.True(overlay.CancelButton.IsHitTestVisible);
    }

    [Fact]
    public void AttachTo_PinsThePieceAcrossTheOverlayTop_AndDisposeRemovesIt()
    {
        var layout = new CanvasLayout();
        var host = new Panel { Layout = layout };

        var attachment = OperationProgressOverlay.AttachTo(host, NewTracker(), draw: true);

        var piece = Assert.IsType<OperationProgressOverlay>(Assert.Single(host.Children));
        Assert.Equal(new CanvasLayout.CanvasPosition(0, 0, 0, null), layout.GetPosition(piece));

        attachment.Dispose();
        Assert.Empty(host.Children);
    }

    [Fact]
    public void AttachTo_AddsNothing_WhenTheHostDrawsItsOwnProgress()
    {
        var host = new Panel { Layout = new CanvasLayout() };

        using var attachment = OperationProgressOverlay.AttachTo(host, NewTracker(), draw: false);

        Assert.Empty(host.Children);
    }

    [Fact]
    public void AttachTo_RefusesAnOverlayThatDoesNotArrangeAbsolutely()
    {
        var host = new Panel();

        Assert.Throws<InvalidOperationException>(() => OperationProgressOverlay.AttachTo(host, NewTracker(), draw: true));
    }

    [Fact]
    public void TheStatusBar_IsTheMetricsSize()
    {
        var cell = new OperationProgressStatusCell(NewTracker());

        Assert.Equal(EditorMetrics.ProgressBarWidth, cell.Bar.Width);
        Assert.Equal(EditorMetrics.ProgressBarHeight, cell.Bar.Height);
    }

    [Fact]
    public void DetachingTheStatusCell_StopsUpdates()
    {
        var tracker = NewTracker();
        var cell = new OperationProgressStatusCell(tracker);

        cell.Detach();
        using var scope = tracker.Begin("Export", cancel: null, longRunning: true);

        Assert.False(cell.Visible);
    }

    [Fact]
    public void TheLine_RunsFromTheTopLeftCorner_AndTheCapsuleSitsBelowIt()
    {
        Assert.Equal((0f, 0f, 250f, (float)EditorMetrics.ProgressLine), OperationProgressOverlay.LineRect(0.25, 1000));
        Assert.Equal((0f, 0f, 1000f, (float)EditorMetrics.ProgressLine), OperationProgressOverlay.LineRect(null, 1000));
        Assert.True(new OperationProgressOverlay(NewTracker()).Padding.Top >= EditorMetrics.ProgressLine);
    }

    [Fact]
    public void AStoppedSource_NoLongerHearsTheTrackerOrItsOperation()
    {
        var tracker = NewTracker();
        var source = new OperationProgressSource(tracker);
        using var first = tracker.Begin("Open", cancel: null, longRunning: true);
        int raised = 0;
        source.Changed += () => raised++;
        source.Stop();
        first.Report(new OperationProgress(0.5, "Reading"));
        using var second = tracker.Begin("Export", cancel: null, longRunning: true);

        Assert.Equal(0, raised);
        Assert.Null(source.Current);
    }
}
