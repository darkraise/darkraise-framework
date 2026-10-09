namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UIShowcase.Dashboard;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;

/// <summary>The Overview screen's working-set logic (spec §5): filter, checked set, retry flow, range swap.</summary>
public class DashboardOverviewViewModelTests
{
    private static async Task<OverviewViewModel> ActivatedVm()
    {
        var vm = new OverviewViewModel();
        await vm.ActivateAsync();
        return vm;
    }

    private readonly record struct ToastCall(string Title, string Message, SemanticVariant Variant);

    private static List<ToastCall> CaptureToasts(OverviewViewModel vm)
    {
        var calls = new List<ToastCall>();
        vm.ToastPresenter = (title, message, variant) => calls.Add(new ToastCall(title, message, variant));
        return calls;
    }

    [Fact]
    public async Task Activation_SeedsTheFullWorkingSet()
    {
        var vm = await ActivatedVm();

        Assert.Equal(28, vm.FilteredRuns.Count);
        Assert.Equal("0 selected", vm.SelectedCountText);
        Assert.False(vm.CanRetry);
    }

    [Fact]
    public void Requeue_FlipsTheCheckedInstance_NotTheFirstValueEqualRow()
    {
        var vm = new OverviewViewModel();
        var first = new JobRun("dup", IconKind.Zap, "Manual", RunStatus.Failed, null, null, "now");
        var second = first with { }; // a distinct instance, value-equal to `first`
        vm.SeedRunsForTest([first, second]);
        vm.SetChecked([second]); // check the SECOND instance

        vm.RetryChecked();

        // Only the checked instance (`second`, index 1) flips to Queued; `first` (index 0) stays Failed.
        // A value-equality IndexOf would flip `first` instead (the first value-equal match).
        Assert.Equal(RunStatus.Failed, vm.FilteredRuns[0].Status);
        Assert.Equal(RunStatus.Queued, vm.FilteredRuns[1].Status);
    }

    [Fact]
    public async Task StatusFilter_NarrowsToTheStatus_AndAllRestores()
    {
        var vm = await ActivatedVm();

        vm.StatusFilterIndex = DashboardSeed.StatusFilters.ToList().IndexOf("Failed");
        Assert.NotEmpty(vm.FilteredRuns);
        Assert.All(vm.FilteredRuns, r => Assert.Equal(RunStatus.Failed, r.Status));

        vm.StatusFilterIndex = 0;
        Assert.Equal(28, vm.FilteredRuns.Count);
    }

    [Fact]
    public async Task SetChecked_DrivesTheCountTextAndRetryEnablement()
    {
        var vm = await ActivatedVm();

        vm.SetChecked([.. vm.FilteredRuns.Take(2)]);

        Assert.Equal("2 selected", vm.SelectedCountText);
        Assert.True(vm.CanRetry);
    }

    [Fact]
    public async Task RetryChecked_FlipsCheckedFailedRowsToQueued_AndToastsSuccess()
    {
        var vm = await ActivatedVm();
        var toasts = CaptureToasts(vm);
        var failed = vm.FilteredRuns.First(r => r.Status == RunStatus.Failed);
        vm.SetChecked([failed]);

        vm.RetryChecked();

        Assert.DoesNotContain(vm.FilteredRuns, r => r.Job == failed.Job && r.Status == RunStatus.Failed);
        Assert.Contains(vm.FilteredRuns, r => r.Job == failed.Job && r.Status == RunStatus.Queued);
        Assert.False(vm.CanRetry);
        Assert.Equal("0 selected", vm.SelectedCountText);
        var toast = Assert.Single(toasts);
        Assert.Equal("Run queued", toast.Title);
        Assert.Contains(failed.Job, toast.Message);
        Assert.Equal(SemanticVariant.Success, toast.Variant);
    }

    [Fact]
    public async Task RetryChecked_MultipleFailedRows_ToastsTheCount()
    {
        var vm = await ActivatedVm();
        var toasts = CaptureToasts(vm);
        var failed = vm.FilteredRuns.Where(r => r.Status == RunStatus.Failed).Take(2).ToList();
        vm.SetChecked(failed);

        vm.RetryChecked();

        Assert.DoesNotContain(vm.FilteredRuns, r => r.Status == RunStatus.Failed && failed.Any(f => f.Job == r.Job));
        var toast = Assert.Single(toasts);
        Assert.Equal("Run queued", toast.Title);
        Assert.Contains("2 runs", toast.Message);
    }

    [Fact]
    public async Task RetryChecked_WithNoFailedRowChecked_StillToasts_NamingTheRun()
    {
        var vm = await ActivatedVm();
        var toasts = CaptureToasts(vm);
        var completed = vm.FilteredRuns.First(r => r.Status == RunStatus.Completed);
        vm.SetChecked([completed]);

        vm.RetryChecked();

        Assert.Equal(RunStatus.Completed, vm.FilteredRuns.First(r => r.Job == completed.Job).Status);
        var toast = Assert.Single(toasts);
        Assert.Equal("Nothing to retry", toast.Title);
        Assert.Contains(completed.Job, toast.Message);
        Assert.Equal(SemanticVariant.Info, toast.Variant);
    }

    [Fact]
    public async Task RetryRun_KebabPath_FlipsOnlyThatRow()
    {
        var vm = await ActivatedVm();
        var toasts = CaptureToasts(vm);
        var failedRows = vm.FilteredRuns.Where(r => r.Status == RunStatus.Failed).ToList();
        Assert.True(failedRows.Count >= 2);

        vm.RetryRun(failedRows[0]);

        Assert.Contains(vm.FilteredRuns, r => r.Job == failedRows[0].Job && r.Status == RunStatus.Queued);
        Assert.Contains(vm.FilteredRuns, r => r.Job == failedRows[1].Job && r.Status == RunStatus.Failed);
        Assert.Equal("Run queued", Assert.Single(toasts).Title);
    }

    [Fact]
    public async Task RetryRun_OnANonFailedRow_IsAnHonestNoOp()
    {
        var vm = await ActivatedVm();
        var toasts = CaptureToasts(vm);
        var running = vm.FilteredRuns.First(r => r.Status == RunStatus.Running);

        vm.RetryRun(running);

        Assert.Equal(RunStatus.Running, vm.FilteredRuns.First(r => r.Job == running.Job).Status);
        Assert.Equal("Nothing to retry", Assert.Single(toasts).Title);
    }

    [Fact]
    public async Task RetryChecked_UnderAFailedFilter_DropsTheFlippedRowFromView()
    {
        var vm = await ActivatedVm();
        vm.ToastPresenter = (_, _, _) => { };
        vm.StatusFilterIndex = DashboardSeed.StatusFilters.ToList().IndexOf("Failed");
        int before = vm.FilteredRuns.Count;
        vm.SetChecked([vm.FilteredRuns[0]]);

        vm.RetryChecked();

        Assert.Equal(before - 1, vm.FilteredRuns.Count);
        Assert.All(vm.FilteredRuns, r => Assert.Equal(RunStatus.Failed, r.Status));
    }

    [Fact]
    public async Task RangeIndex_SwapsTheCurrentRange()
    {
        var vm = await ActivatedVm();
        Assert.Equal("24 hours", vm.CurrentRange.Label);

        bool rangeChanged = false;
        vm.PropertyChanged += (_, e) => rangeChanged |= e.PropertyName == nameof(OverviewViewModel.CurrentRange);
        vm.RangeIndex = 2;

        Assert.True(rangeChanged);
        Assert.Equal("30 days", vm.CurrentRange.Label);
        Assert.Equal(30, vm.CurrentRange.Completed.Length);
    }

    [Fact]
    public async Task Refresh_RepublishesTheSameWorkingSet()
    {
        var vm = await ActivatedVm();
        bool published = false;
        vm.PropertyChanged += (_, e) => published |= e.PropertyName == nameof(OverviewViewModel.FilteredRuns);

        vm.Refresh();

        Assert.True(published);
        Assert.Equal(28, vm.FilteredRuns.Count);
    }
}
