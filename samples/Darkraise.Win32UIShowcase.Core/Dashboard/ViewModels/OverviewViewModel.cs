namespace Darkraise.Win32UIShowcase.Dashboard.ViewModels;

using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// The Overview page (dashboard spec §6): stat cards, the range-switchable "Jobs per hour"
/// chart, the "Run outcomes" donut, and the "Recent runs" working set — status filter,
/// checked-row tracking, and the retry flow. Transient: each dashboard window gets a fresh
/// seeded screen (the shell holds live controls, so the whole VM graph is per-window).
/// </summary>
[ViewModel(ServiceLifetime.Transient)]
public sealed class OverviewViewModel : DarkraiseScreen
{
    private List<JobRun> _runs = [];
    private IReadOnlyList<JobRun> _filteredRuns = [];
    private IReadOnlyList<JobRun> _checkedRuns = [];
    private int _rangeIndex;
    private int _statusFilterIndex;

    public OverviewViewModel()
    {
        DisplayName = "Overview";
        RetryCommand = new RelayCommand(RetryChecked);
        RefreshCommand = new RelayCommand(Refresh);
    }

    // ── Seams supplied by the host (shell VM / view) ──

    /// <summary>The hosting window — needed for the kebab ContextMenu's HWND anchor.</summary>
    public Window? HostWindow { get; set; }

    /// <summary>Presents a toast in the hosting window: (title, message, variant).</summary>
    public Action<string, string, SemanticVariant>? ToastPresenter { get; set; }

    // ── Static working set ──

    public IReadOnlyList<StatSeed> Stats => DashboardSeed.Stats;
    public IReadOnlyList<ChartRange> ChartRanges => DashboardSeed.ChartRanges;
    public IReadOnlyList<string> StatusFilters => DashboardSeed.StatusFilters;

    public ChartRange CurrentRange => DashboardSeed.ChartRanges[_rangeIndex];

    // ── Bound state ──

    public int RangeIndex
    {
        get => _rangeIndex;
        set => Set(ref _rangeIndex, value, nameof(RangeIndex), () => OnPropertyChanged(nameof(CurrentRange)));
    }

    public int StatusFilterIndex
    {
        get => _statusFilterIndex;
        set => Set(ref _statusFilterIndex, value, nameof(StatusFilterIndex), ApplyFilter);
    }

    public IReadOnlyList<JobRun> FilteredRuns
    {
        get => _filteredRuns;
        private set => Set(ref _filteredRuns, value);
    }

    public string SelectedCountText => $"{_checkedRuns.Count} selected";
    public bool CanRetry => _checkedRuns.Count > 0;

    public RelayCommand RetryCommand { get; }
    public RelayCommand RefreshCommand { get; }

    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        _runs = DashboardSeed.CreateRuns();
        ApplyFilter();
        return Task.CompletedTask;
    }

    /// <summary>The grid's checked set changed (the DataGrid clears it on every reassignment).</summary>
    public void SetChecked(IReadOnlyList<JobRun> checkedRuns)
    {
        _checkedRuns = checkedRuns;
        OnPropertyChanged(nameof(SelectedCountText));
        OnPropertyChanged(nameof(CanRetry));
    }

    /// <summary>Test seam: seed an explicit run set. The real VM seeds unique job names, so the
    /// value-equal collision that <c>Requeue</c>'s identity lookup guards against cannot arise from the
    /// seed alone.</summary>
    internal void SeedRunsForTest(IReadOnlyList<JobRun> runs)
    {
        _runs = [.. runs];
        ApplyFilter();
    }

    /// <summary>Toolbar "Retry run": flips every checked Failed row to Queued and toasts.</summary>
    public void RetryChecked()
    {
        var failed = _checkedRuns.Where(r => r.Status == RunStatus.Failed).ToList();
        if (failed.Count == 0)
        {
            var name = _checkedRuns.Count > 0 ? _checkedRuns[0].Job : "The selection";
            ToastPresenter?.Invoke("Nothing to retry", $"{name} is not a failed run.", SemanticVariant.Info);
            return;
        }

        foreach (var run in failed)
            Requeue(run);
        SetChecked([]);
        ApplyFilter();
        string message =
            failed.Count == 1
                ? $"{failed[0].Job} has been queued to run again."
                : $"{failed.Count} runs have been queued to run again.";
        ToastPresenter?.Invoke("Run queued", message, SemanticVariant.Success);
    }

    /// <summary>Kebab-menu "Retry" for a single row — same rules as the toolbar button.</summary>
    public void RetryRun(JobRun run)
    {
        if (run.Status != RunStatus.Failed)
        {
            ToastPresenter?.Invoke("Nothing to retry", $"{run.Job} is not a failed run.", SemanticVariant.Info);
            return;
        }

        Requeue(run);
        SetChecked([]);
        ApplyFilter();
        ToastPresenter?.Invoke("Run queued", $"{run.Job} has been queued to run again.", SemanticVariant.Success);
    }

    /// <summary>Toolbar refresh: re-publishes the same deterministic working set (spec §5).</summary>
    public void Refresh() => ApplyFilter();

    private void Requeue(JobRun run)
    {
        // Reference identity, not value equality: JobRun is a record, so a future seed with two
        // value-equal rows would let IndexOf flip the wrong (first-matching) instance.
        int index = _runs.FindIndex(r => ReferenceEquals(r, run));
        if (index >= 0)
            _runs[index] = run with { Status = RunStatus.Queued };
    }

    private void ApplyFilter()
    {
        FilteredRuns =
            _statusFilterIndex <= 0 ? [.. _runs] : [.. _runs.Where(r => r.Status == (RunStatus)(_statusFilterIndex - 1))];
    }
}
