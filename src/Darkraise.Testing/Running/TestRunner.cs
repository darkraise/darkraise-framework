using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using Darkraise.Testing.Reporting;

namespace Darkraise.Testing.Running;

/// <summary>Runs a list of test cases on dedicated worker threads.</summary>
public static class TestRunner
{
    /// <summary>Runs the cases and reports each result as it ends.</summary>
    /// <param name="cases">The cases, in registry order; their identifiers must be unique.</param>
    /// <param name="options">How the run is carried out.</param>
    /// <param name="output">The writer that receives the result lines.</param>
    /// <param name="error">The writer that receives a line as each test starts.</param>
    /// <param name="timeProvider">The clock that times the tests and their limits.</param>
    /// <param name="cancellationToken">The token that ends the run early.</param>
    /// <returns>A task that completes with the run's summary once every case has ended or the run has ended early.</returns>
    /// <exception cref="ArgumentException">Two cases share an identifier; no body has run.</exception>
    public static Task<TestRunSummary> RunAsync(
        IReadOnlyList<TestCase> cases,
        TestRunOptions options,
        TextWriter output,
        TextWriter error,
        TimeProvider timeProvider,
        CancellationToken cancellationToken
    ) => RunCore(cases, options, output, error, timeProvider, validateIds: true, cancellationToken);

    internal static Task<TestRunSummary> RunCore(
        IReadOnlyList<TestCase> cases,
        TestRunOptions options,
        TextWriter output,
        TextWriter error,
        TimeProvider timeProvider,
        bool validateIds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Workers, 1, nameof(options));
        if (ReportPaths.Overlap(options.JournalPath, options.ResultsPath, options.JUnitPath))
            throw new ArgumentException(ReportPaths.Conflict, nameof(options));
        FixturePool? fixtures = null;
        HashSet<string>? ids = validateIds ? new(cases.Count, StringComparer.Ordinal) : null;
        foreach (TestCase testCase in cases)
        {
            ArgumentNullException.ThrowIfNull(testCase, nameof(cases));
            if (testCase.Fixtures is { } shared && testCase.Skip is null && (!testCase.Explicit || options.IncludeExplicit))
                (fixtures ??= new()).Include(shared);
            if (ids is not null && !ids.Add(testCase.Id))
                throw new ArgumentException("duplicate test id: " + testCase.Id);
        }
        return new Run(
            cases,
            options,
            new RunWriter(output, error, options.Verbose, options.ProgramName),
            timeProvider,
            fixtures
        ).ExecuteAsync(cancellationToken);
    }

    // One lock guards every case's state, the results and the early end, and covers each start and end event, so no
    // case starts or ends once the run has been concluded. Bodies run, and tokens are cancelled, outside it.
    private sealed class Run(
        IReadOnlyList<TestCase> cases,
        TestRunOptions options,
        RunWriter writer,
        TimeProvider timeProvider,
        FixturePool? fixtures
    )
    {
        private readonly object gate = new();
        private readonly Scheduler scheduler = new(cases);
        private readonly TestResult?[] results = new TestResult?[cases.Count];
        private readonly Dictionary<int, CaseRun> inProgress = [];
        private readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int recorded;
        private int workersRunning;
        private ExceptionDispatchInfo? failure;
        private string? endReason;
        private ITimer? endTimer;
        private bool concluded;
        private bool failFast;
        private List<FixtureRegistration[]>? unstarted;

        public async Task<TestRunSummary> ExecuteAsync(CancellationToken cancellationToken)
        {
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            // The reports carry the run's start and end times.
            DateTimeOffset startedAt = timeProvider.GetUtcNow();
            if (options.JournalPath is { } journalPath && !writer.OpenJournal(journalPath, cases))
            {
                TestResult[] unrun =
                [
                    .. cases.Select(testCase => new TestResult(testCase, TestOutcome.NotRun, TimeSpan.Zero, null, "")),
                ];
                return new TestRunSummary(0, 0, 0, unrun.Length, unrun, EndedEarly: false, WriteFailed: true)
                {
                    WriteFailure = writer.WriteFailure,
                };
            }

            TestResult[] snapshot;
            string? reason;
            try
            {
                if (options.Banner is { } banner)
                    writer.Banner(banner);

                using (cancellationToken.Register(() => Guarded(() => EndEarly("the run was cancelled"))))
                {
                    int workers = Math.Min(options.Workers, cases.Count);
                    workersRunning = workers;
                    if (workers == 0)
                        finished.TrySetResult();
                    for (int i = 0; i < workers; i++)
                        new Thread(Work) { IsBackground = true, Name = $"darkraise-testing worker {i + 1}" }.Start();
                    await finished.Task.ConfigureAwait(false);
                }
                failure?.Throw();
                lock (gate)
                {
                    if (failFast)
                        Conclude();
                }
                if (unstarted is { } pending)
                {
                    try
                    {
                        // A synchronous Dispose can block too. Keep the grace limit outside user code.
                        await Task.Run(() => fixtures!.ReleaseRemainingAsync(pending), CancellationToken.None)
                            .WaitAsync(options.GracePeriod, timeProvider, CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    catch (Exception error)
                    {
                        endReason = (endReason is null ? "" : endReason + ". ") + "Fixture cleanup failed: " + error.Message;
                        writer.Banner(endReason);
                    }
                }

                lock (gate)
                {
                    // Each slot has a terminal result. Late returns observe concluded under this lock.
                    snapshot = results!;
                    reason = endReason;
                    endTimer?.Dispose();
                }
            }
            finally
            {
                // Once the run has concluded no case writes again, so the journal can close under a body still running.
                writer.CloseJournal();
            }
            DateTimeOffset endedAt = timeProvider.GetUtcNow();
            if (options.ResultsPath is { } resultsPath)
                WriteReport(resultsPath, () => TrxWriter.Write(resultsPath, startedAt, endedAt, snapshot));
            if (options.JUnitPath is { } junitPath)
                WriteReport(junitPath, () => JUnitWriter.Write(junitPath, options.ProgramName, startedAt, endedAt, snapshot));

            int passed = 0,
                failed = 0,
                skipped = 0,
                notRun = 0;
            foreach (var result in snapshot)
            {
                switch (result.Outcome)
                {
                    case TestOutcome.Passed:
                        passed++;
                        break;
                    case TestOutcome.Failed:
                        failed++;
                        break;
                    case TestOutcome.Skipped:
                        skipped++;
                        break;
                    case TestOutcome.NotRun:
                        notRun++;
                        break;
                }
            }
            writer.Result(passed, failed, skipped, notRun);
            return new TestRunSummary(passed, failed, skipped, notRun, snapshot, reason is not null, writer.WriteFailed)
            {
                EndReason = reason,
                WriteFailure = writer.WriteFailure,
            };
        }

        private void WriteReport(string path, Action write)
        {
            try
            {
                write();
            }
            catch (Exception exception) when (RunWriter.IsWriteFailure(exception))
            {
                writer.ReportWriteFailure(path, exception);
            }
        }

        private void Work()
        {
            // A thread's flow is never suppressed when it starts, so the capture is never null.
            ExecutionContext baseline = ExecutionContext.Capture()!;
            // A timer receives the individual case as state. Never reuse a case or a cancellation token.
            TimerCallback timeout = state => Guarded(() => OnLimit((CaseRun)state!));
            ContextCallback invoke = state => Invoke((CaseRun)state!, timeout);
            try
            {
                while (scheduler.TryTake(out int index))
                {
                    try
                    {
                        Execute(index, baseline, invoke);
                    }
                    finally
                    {
                        scheduler.Release(index);
                    }
                }
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
            finally
            {
                if (Interlocked.Decrement(ref workersRunning) == 0)
                    finished.TrySetResult();
            }
        }

        private void Execute(int index, ExecutionContext baseline, ContextCallback invoke)
        {
            TestCase testCase = cases[index];
            CaseRun run;
            lock (gate)
            {
                // A case handed out as the run ends never starts; the conclusion records it as not run.
                if (endReason is not null || concluded || failFast)
                    return;
                if ((testCase.Skip ?? (testCase.Explicit && !options.IncludeExplicit ? "explicit test" : null)) is { } reason)
                {
                    Record(index, new TestResult(testCase, TestOutcome.Skipped, TimeSpan.Zero, reason, ""));
                    return;
                }
                run = new CaseRun(index, testCase, testCase.Timeout ?? options.DefaultTimeout);
                inProgress.Add(index, run);
                writer.Start(testCase);
                options.Observer?.OnStarted(testCase);
            }
            // Each case runs on a fresh copy of the worker's starting context, so a culture or an ambient value a
            // body sets never reaches the next case.
            ExecutionContext.Run(baseline.CreateCopy(), invoke, run);
        }

        private void Invoke(CaseRun run, TimerCallback timeout)
        {
            TestContext context = new(run.Output, run.Cancellation.Token);
            TestContext.Enter(context);
            ITimer? limitTimer =
                run.Limit > TimeSpan.Zero ? timeProvider.CreateTimer(timeout, run, run.Limit, Timeout.InfiniteTimeSpan) : null;
            Exception? thrown = null;
            long before = timeProvider.GetTimestamp();
            try
            {
                ValueTask invocation = run.Case.Fixtures is null
                    ? run.Case.Body(context)
                    : fixtures!.InvokeAsync(run.Case, context);
                if (invocation.IsCompleted)
                    invocation.GetAwaiter().GetResult();
                else
                    invocation.AsTask().GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                thrown = exception;
            }
            long after = timeProvider.GetTimestamp();
            limitTimer?.Dispose();
            TimeSpan duration = timeProvider.GetElapsedTime(before, after);

            lock (gate)
            {
                run.BodyReturned = true;
                run.GraceTimer?.Dispose();
                // The run was concluded while this body ran: its result is already recorded, or the run failed.
                if (results[run.Index] is not null || concluded)
                    return;
                Record(run.Index, Outcome(run, thrown, duration));
            }
        }

        // Called under the lock.
        private TestResult Outcome(CaseRun run, Exception? thrown, TimeSpan duration)
        {
            TestCase testCase = run.Case;
            string output = run.Output.Text;
            // A busy thread pool can delay the timer until after the worker disposed it.
            if (run.TimedOut || (run.Limit > TimeSpan.Zero && duration >= run.Limit))
                return new(testCase, TestOutcome.Failed, duration, TimeoutMessage(run.Limit), output) { TimedOut = true };
            return thrown switch
            {
                null => new(testCase, TestOutcome.Passed, duration, null, output),
                OperationCanceledException when endReason is not null => new(
                    testCase,
                    TestOutcome.NotRun,
                    duration,
                    endReason,
                    output
                ),
                SkipException skip => new(testCase, TestOutcome.Skipped, duration, skip.Message, output),
                _ => new(testCase, TestOutcome.Failed, duration, FailureMessage(thrown), output),
            };
        }

        private void OnLimit(CaseRun run)
        {
            lock (gate)
            {
                if (concluded || run.BodyReturned || results[run.Index] is not null)
                    return;
                run.TimedOut = true;
                run.GraceTimer = timeProvider.CreateTimer(
                    _ => Guarded(() => OnGraceExpired(run)),
                    null,
                    options.GracePeriod,
                    Timeout.InfiniteTimeSpan
                );
            }
            Cancel(run.Cancellation);
        }

        private void OnGraceExpired(CaseRun run)
        {
            lock (gate)
            {
                if (concluded || run.BodyReturned || results[run.Index] is not null)
                    return;
            }
            EndEarly($"the run ended: {run.Case.Id} did not stop after its timeout");
        }

        private void EndEarly(string reason)
        {
            CancellationTokenSource[] running;
            lock (gate)
            {
                if (concluded || endReason is not null || recorded == cases.Count)
                    return;
                endReason = reason;
                scheduler.Stop();
                if (inProgress.Count == 0)
                {
                    Conclude();
                    return;
                }
                running = [.. inProgress.Values.Select(run => run.Cancellation)];
                endTimer = timeProvider.CreateTimer(
                    _ => Guarded(ConcludeAfterGrace),
                    null,
                    options.GracePeriod,
                    Timeout.InfiniteTimeSpan
                );
            }
            foreach (CancellationTokenSource cancellation in running)
                Cancel(cancellation);
        }

        private void ConcludeAfterGrace()
        {
            lock (gate)
                Conclude();
        }

        // Called under the lock.
        private void Record(int index, TestResult result)
        {
            if (options.FailFast && result.Outcome == TestOutcome.Failed)
            {
                failFast = true;
                scheduler.Stop();
            }
            results[index] = result;
            recorded++;
            inProgress.Remove(index);
            writer.End(result);
            options.Observer?.OnEnded(result);
            if (endReason is not null && inProgress.Count == 0)
                Conclude();
        }

        // Called under the lock, once the run is ending and either every case in progress has ended or the grace
        // period is over. A body still running is abandoned on its worker thread, and its result is decided here.
        private void Conclude()
        {
            if (concluded)
                return;
            concluded = true;
            endTimer?.Dispose();
            for (int index = 0; index < results.Length; index++)
            {
                if (results[index] is not null)
                    continue;
                TestCase testCase = cases[index];
                if (
                    !inProgress.ContainsKey(index)
                    && testCase.Fixtures is { } shared
                    && testCase.Skip is null
                    && (!testCase.Explicit || options.IncludeExplicit)
                )
                    (unstarted ??= []).Add(shared);
                TestResult result = inProgress.TryGetValue(index, out CaseRun? run)
                    ? new(
                        testCase,
                        TestOutcome.Failed,
                        TimeSpan.Zero,
                        run.TimedOut ? TimeoutMessage(run.Limit) : "the run ended while this test was running",
                        run.Output.Text
                    )
                    {
                        TimedOut = run.TimedOut,
                    }
                    : new(testCase, TestOutcome.NotRun, TimeSpan.Zero, endReason ?? "stopped after first failure", "");
                results[index] = result;
                recorded++;
                writer.End(result);
                options.Observer?.OnEnded(result);
            }
            inProgress.Clear();
            finished.TrySetResult();
        }

        // The token is cancelled at once, but its callbacks, and so a body's continuations, run on the thread pool,
        // never on the timer thread or the thread that cancelled the run. A callback that throws faults only the
        // returned task, which nothing awaits: the body sees the cancellation either way.
        private static void Cancel(CancellationTokenSource cancellation) => _ = cancellation.CancelAsync();

        // A timer or token callback that throws would end the process; a failure there fails the run instead.
        private void Guarded(Action callback)
        {
            try
            {
                callback();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        // An exception outside a body (a writer that throws) concludes the run at once: every case in progress is
        // told to stop, no timer fires into it and nothing more is written, and RunAsync rethrows the exception
        // without waiting for a body that may never return.
        private void Fail(Exception exception)
        {
            CancellationTokenSource[] running = [];
            lock (gate)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
                scheduler.Stop();
                concluded = true;
                endTimer?.Dispose();
                foreach (CaseRun run in inProgress.Values)
                    run.GraceTimer?.Dispose();
                running = [.. inProgress.Values.Select(run => run.Cancellation)];
                inProgress.Clear();
            }
            foreach (CancellationTokenSource cancellation in running)
                Cancel(cancellation);
            finished.TrySetResult();
        }

        private static string TimeoutMessage(TimeSpan limit) =>
            "timed out after " + limit.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s";

        private static string FailureMessage(Exception exception) =>
            exception switch
            {
                TestFailedException => exception.Message,
                AssertionFailedException => exception.Message + "\n" + exception.StackTrace,
                _ => (exception.GetType().FullName ?? exception.GetType().Name)
                    + ": "
                    + exception.Message
                    + "\n"
                    + exception.StackTrace,
            };
    }

    private sealed class CaseRun(int index, TestCase testCase, TimeSpan limit)
    {
        public int Index { get; } = index;

        public TestCase Case { get; } = testCase;

        public TimeSpan Limit { get; } = limit;

        public CancellationTokenSource Cancellation { get; } = new();

        public CaseOutput Output { get; } = new();

        public bool TimedOut { get; set; }

        public bool BodyReturned { get; set; }

        public ITimer? GraceTimer { get; set; }
    }

    private sealed class CaseOutput : ITestOutputHelper
    {
        private StringBuilder? text;

        public string Text
        {
            get
            {
                var buffer = Volatile.Read(ref text);
                if (buffer is null)
                    return "";
                lock (buffer)
                    return buffer.ToString();
            }
        }

        public void WriteLine(string message)
        {
            // The buffer is private and never replaced. Silent tests allocate no lock or buffer.
            var buffer = LazyInitializer.EnsureInitialized(ref text, static () => new StringBuilder());
            lock (buffer)
                buffer.Append(message).Append('\n');
        }
    }
}
