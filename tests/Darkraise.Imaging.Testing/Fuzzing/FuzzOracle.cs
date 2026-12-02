using System.Diagnostics;
using Darkraise.Data.Drivers;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// Runs a target on one input on its own worker thread, under a deadline, and classifies the outcome: hang, contract,
/// overcap, crash or pass, in that order of precedence. One worker serves every input, so its buffer-pool cache
/// survives between runs; a worker that misses its deadline is abandoned and replaced on the next call.
/// </summary>
public sealed class FuzzOracle : IDisposable
{
    /// <summary>The deadline under a campaign, above libFuzzer's own -timeout.</summary>
    public static TimeSpan RunDeadline { get; } = TimeSpan.FromSeconds(20);

    /// <summary>The deadline of a replay.</summary>
    public static TimeSpan ReplayDeadline { get; } = TimeSpan.FromSeconds(10);

    /// <summary>The deadline of the per-push replay theory.</summary>
    public static TimeSpan TheoryDeadline { get; } = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

    // Created on the first evaluation: under a campaign, instrumented code may run only after the fuzzer's trace map
    // exists, and the worker is where target code runs.
    private Worker? _worker;
    private bool _disposed;

    /// <summary>The sink the last evaluation's target created, or null when it created none.</summary>
    public ContractSink? LastSink { get; private set; }

    public FuzzVerdict Evaluate(FuzzTarget target, ReadOnlyMemory<byte> input, TimeSpan deadline)
    {
        ArgumentNullException.ThrowIfNull(target);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var run = new Run(target, input, deadline);
        _worker ??= new Worker();
        var watch = Stopwatch.StartNew();
        _worker.Post(run);
        bool finished = run.Wait(deadline + Grace);
        if (!finished)
        {
            _worker.Abandon();
            _worker = null;
        }

        LastSink = run.Context?.Sink;
        return Classify(run, finished, finished ? run.Elapsed : watch.Elapsed);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _worker?.Abandon();
        _worker = null;
    }

    private static FuzzVerdict Classify(Run run, bool finished, TimeSpan elapsed)
    {
        FuzzBudgets budgets = run.Target.Budgets;
        long maxRequest = Interlocked.Read(ref run.MaxRequest);
        long identify = Interlocked.Read(ref run.IdentifyBytes);
        long buffer = Interlocked.Read(ref run.BufferBytes);
        long heap = run.HeapBytes;
        ContractSink? sink = run.Context?.Sink;

        FuzzVerdict Verdict(FuzzKind kind, string? message, Exception? error) =>
            new(kind, message, error?.GetType().FullName, error?.StackTrace, maxRequest, identify, buffer, heap, elapsed);

        // A run that returns inside the grace period has still missed its deadline.
        if (!finished || run.DeadlineHit || elapsed > run.Deadline)
        {
            string rows = sink is null ? "none" : string.Join(", ", sink.RowsSeen);
            string identifyState = run.Context?.IdentifyDone == true ? "yes" : "no";
            return Verdict(
                FuzzKind.Hang,
                $"no result within {run.Deadline.TotalMilliseconds} ms: identify: {identifyState}; rows: [{rows}]; requested: {buffer} bytes",
                null
            );
        }

        Exception? error = run.Error;
        if (sink?.Violation is string violation)
            return Verdict(FuzzKind.Contract, violation, error);

        var exceeded = new List<string>();
        if (maxRequest > budgets.MaxRequest)
            exceeded.Add($"MaxRequest {maxRequest} > {budgets.MaxRequest} bytes");
        if (identify > budgets.IdentifyBudget)
            exceeded.Add($"IdentifyBudget {identify} > {budgets.IdentifyBudget} bytes");
        if (buffer > budgets.BufferBudget)
            exceeded.Add($"BufferBudget {buffer} > {budgets.BufferBudget} bytes");
        if (heap > budgets.HeapCeiling)
            exceeded.Add($"HeapCeiling {heap} > {budgets.HeapCeiling} bytes");
        if (exceeded.Count > 0)
            return Verdict(FuzzKind.Overcap, string.Join("; ", exceeded), error);

        if (error is not null && !IsExpected(run.Target, error))
            return Verdict(FuzzKind.Crash, $"{error.GetType().FullName}: {error.Message}", error);
        return Verdict(FuzzKind.Pass, error?.Message, error);
    }

    private static bool IsExpected(FuzzTarget target, Exception error) =>
        target.Expected is { } expected ? expected(error) : error is FileFormatException and not CodecFaultException;

    private sealed class Run(FuzzTarget target, ReadOnlyMemory<byte> input, TimeSpan deadline)
    {
        private readonly object _gate = new();
        private bool _done;

        public FuzzTarget Target { get; } = target;
        public ReadOnlyMemory<byte> Input { get; } = input;
        public TimeSpan Deadline { get; } = deadline;

        // Written by the worker, read by the caller, possibly while the worker is still running after a missed wait.
        public long MaxRequest;
        public long IdentifyBytes;
        public long BufferBytes;
        public volatile FuzzContext? Context;
        public long HeapBytes;
        public Exception? Error;
        public bool DeadlineHit;
        public TimeSpan Elapsed;

        public void Request(long length, bool identifyDone)
        {
            Interlocked.Add(ref BufferBytes, length);
            if (!identifyDone)
                Interlocked.Add(ref IdentifyBytes, length);
            if (length > Interlocked.Read(ref MaxRequest))
                Interlocked.Exchange(ref MaxRequest, length);
        }

        public void Finish()
        {
            lock (_gate)
            {
                _done = true;
                Monitor.PulseAll(_gate);
            }
        }

        public bool Wait(TimeSpan timeout)
        {
            var watch = Stopwatch.StartNew();
            lock (_gate)
            {
                while (!_done)
                {
                    TimeSpan left = timeout - watch.Elapsed;
                    if (left <= TimeSpan.Zero || !Monitor.Wait(_gate, left))
                        return _done;
                }
                return true;
            }
        }
    }

    private sealed class Worker
    {
        private readonly object _gate = new();
        private Run? _pending;
        private bool _exit;

        public Worker()
        {
            var thread = new Thread(Loop) { IsBackground = true, Name = "fuzz oracle" };
            thread.Start();
        }

        public void Post(Run run)
        {
            lock (_gate)
            {
                _pending = run;
                Monitor.Pulse(_gate);
            }
        }

        /// <summary>Asks the worker to exit once it is idle; a worker stuck in a target never gets there.</summary>
        public void Abandon()
        {
            lock (_gate)
            {
                _exit = true;
                Monitor.Pulse(_gate);
            }
        }

        private void Loop()
        {
            while (true)
            {
                Run run;
                lock (_gate)
                {
                    while (_pending is null && !_exit)
                        Monitor.Wait(_gate);
                    if (_pending is null)
                        return;
                    run = _pending;
                    _pending = null;
                }
                Execute(run);
            }
        }

        private static void Execute(Run run)
        {
            using var deadline = new CancellationTokenSource(run.Deadline);
            var context = new FuzzContext(deadline.Token);
            run.Context = context;
            CodecBuffers.AcquiredForTests = length => run.Request(length, context.IdentifyDone);
            DatabaseBuffers.RequestedForTests = length => run.Request(length, context.IdentifyDone);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            try
            {
                run.Target.Run(run.Input, context);
            }
            catch (Exception ex)
            {
                run.Error = ex;
                run.DeadlineHit = ex is OperationCanceledException cancelled && cancelled.CancellationToken == deadline.Token;
            }
            finally
            {
                CodecBuffers.AcquiredForTests = null;
                DatabaseBuffers.RequestedForTests = null;
                run.HeapBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                run.Elapsed = watch.Elapsed;
                run.Finish();
            }
        }
    }
}
