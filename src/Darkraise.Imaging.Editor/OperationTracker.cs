using System.Collections.ObjectModel;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Win32UI.Core;

namespace Darkraise.Imaging.Editor;

public sealed class RunningOperation : ObservableObject
{
    private readonly CancellationTokenSource? _cancel;
    private double? _fraction;
    private string _phase = "";
    private bool _completed;

    internal RunningOperation(string name, CancellationTokenSource? cancel, DateTimeOffset startedUtc)
    {
        Name = name;
        _cancel = cancel;
        StartedUtc = startedUtc;
    }

    public string Name { get; }
    public bool CanCancel => _cancel is not null;
    internal DateTimeOffset StartedUtc { get; }

    public double? Fraction
    {
        get => _fraction;
        private set => Set(ref _fraction, value);
    }

    public string Phase
    {
        get => _phase;
        private set => Set(ref _phase, value);
    }

    internal void Apply(OperationProgress progress)
    {
        Fraction = progress.Fraction;
        Phase = progress.Phase;
    }

    // Set synchronously by OperationTracker.Complete, before the removal from Running/_pending is
    // posted: the caller's CancellationTokenSource can already be disposed by the time that posted
    // removal drains (reverse-order `using var cts = …; using var scope = …;` disposes the scope
    // first, then the token, both synchronously), so Cancel must stop reaching it the instant
    // completion is known rather than only once the row disappears from Running.
    internal void MarkCompleted() => _completed = true;

    public void Cancel()
    {
        if (_completed)
            return;
        _cancel?.Cancel();
    }
}

/// <summary>
/// FR-UI-16 funnel (doc 12 §Status bar &amp; long-operation UX). Every engine call site wraps its work in
/// <see cref="Begin"/>, which supplies the <see cref="IProgress{T}"/> the FR-ENG-07 engine convention takes.
/// </summary>
public sealed class OperationTracker
{
    public static readonly TimeSpan SurfaceDelay = TimeSpan.FromMilliseconds(500);

    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly List<RunningOperation> _pending = [];
    private readonly Action<TimeSpan, Action> _schedule;

    /// <param name="post">
    /// Marshals <see cref="Report"/> and <see cref="Complete"/> onto the UI thread — the two calls that
    /// carry engine progress and completion, which arrive on engine threads (doc 00). <see cref="Begin"/>
    /// and <see cref="Tick"/> mutate <see cref="Running"/> and the pending queue directly and must only
    /// ever be called from the UI thread; nothing in this type enforces that precondition. Defaults to
    /// <c>MessageLoop.BeginInvoke</c>, like every other marshalling seam in the app: an omitted
    /// argument then fails safe by never delivering, rather than silently mutating
    /// <see cref="Running"/> from an engine thread.
    /// </param>
    /// <param name="time">The clock operations are timed against, and the one the default scheduler delays on.</param>
    /// <param name="schedule">
    /// Runs a callback after a delay, which drives the reveal tick. Defaults to a delay on <paramref name="time"/>; tests supply one that moves time by hand.
    /// </param>
    public OperationTracker(TimeProvider time, Action<Action>? post = null, Action<TimeSpan, Action>? schedule = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
        _post = post ?? MessageLoop.BeginInvoke;
        // The reveal's driver (v0.32, D81, superseding D61's deferral): one tick per short operation,
        // posted to the UI thread because Tick mutates Running. Injectable so tests move time by hand.
        _schedule =
            schedule ?? ((delay, callback) => Task.Delay(delay, time).ContinueWith(_ => callback(), TaskScheduler.Default));
    }

    public ObservableCollection<RunningOperation> Running { get; } = [];

    public OperationScope Begin(string displayName, CancellationTokenSource? cancel = null, bool longRunning = false)
    {
        var operation = new RunningOperation(displayName, cancel, _time.GetUtcNow());
        if (longRunning)
            Running.Add(operation);
        else
        {
            _pending.Add(operation);
            ScheduleTick(SurfaceDelay);
        }
        return new OperationScope(this, operation);
    }

    private void ScheduleTick(TimeSpan delay) => _schedule(delay, () => _post(Tick));

    public void Tick()
    {
        var now = _time.GetUtcNow();
        var due = _pending.Where(op => now - op.StartedUtc >= SurfaceDelay).ToArray();
        foreach (var operation in due)
        {
            _pending.Remove(operation);
            Running.Add(operation);
        }

        // A timer can fire a hair before the operation it was set for comes due, and that operation would
        // then wait for a tick nobody sends. Reschedule for the soonest one still pending.
        if (_pending.Count > 0)
        {
            var soonest = _pending.Min(op => op.StartedUtc) + SurfaceDelay - now;
            ScheduleTick(soonest > TimeSpan.Zero ? soonest : TimeSpan.FromMilliseconds(1));
        }
    }

    internal void Report(RunningOperation operation, OperationProgress progress) => _post(() => operation.Apply(progress));

    internal void Complete(RunningOperation operation)
    {
        // Synchronous and immediate, not deferred into the posted closure below: the caller may
        // dispose the CancellationTokenSource it owns right after this call returns (the reverse-order
        // `using` pattern H2-20 uses), and the collection removal can still be sitting in the post
        // queue when that happens. Cancel must already be inert by then, or it reaches a disposed
        // token and throws ObjectDisposedException from a UI event handler.
        operation.MarkCompleted();
        _post(() =>
        {
            Running.Remove(operation);
            _pending.Remove(operation);
        });
    }
}

public sealed class OperationScope : IProgress<OperationProgress>, IDisposable
{
    private readonly OperationTracker _tracker;
    private readonly RunningOperation _operation;
    private bool _disposed;

    internal OperationScope(OperationTracker tracker, RunningOperation operation)
    {
        _tracker = tracker;
        _operation = operation;
    }

    // Not System.Progress<T>: its Report is asynchronous by contract, so it races a caller that reads the
    // fraction back and marshals nowhere when the scope is created off the UI thread.
    public IProgress<OperationProgress> Progress => this;

    public void Report(OperationProgress value) => _tracker.Report(_operation, value);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _tracker.Complete(_operation);
    }
}
