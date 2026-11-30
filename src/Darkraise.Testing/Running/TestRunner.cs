using System.Runtime.ExceptionServices;
using System.Text;

namespace Darkraise.Testing.Running;

/// <summary>Runs a list of test cases on dedicated worker threads.</summary>
public static class TestRunner
{
    /// <summary>Runs the cases and reports each result as it ends.</summary>
    /// <param name="cases">The cases, in registry order; their identifiers must be unique.</param>
    /// <param name="options">How the run is carried out.</param>
    /// <param name="output">The writer that receives the result lines.</param>
    /// <param name="error">The writer that receives a line as each test starts.</param>
    /// <param name="timeProvider">The clock that times the tests.</param>
    /// <param name="cancellationToken">The token that ends the run early.</param>
    /// <returns>A task that completes with the run's summary once every case has ended.</returns>
    /// <exception cref="ArgumentException">Two cases share an identifier; no body has run.</exception>
    public static Task<TestRunSummary> RunAsync(
        IReadOnlyList<TestCase> cases,
        TestRunOptions options,
        TextWriter output,
        TextWriter error,
        TimeProvider timeProvider,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Workers, 1, nameof(options));
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (TestCase testCase in cases)
        {
            ArgumentNullException.ThrowIfNull(testCase, nameof(cases));
            if (!ids.Add(testCase.Id))
                throw new ArgumentException("duplicate test id: " + testCase.Id);
        }
        return new Run(cases, options, new RunWriter(output, error, options.Verbose), timeProvider).ExecuteAsync();
    }

    private sealed class Run(IReadOnlyList<TestCase> cases, TestRunOptions options, RunWriter writer, TimeProvider timeProvider)
    {
        private readonly Scheduler scheduler = new(cases);
        private readonly TestResult?[] results = new TestResult?[cases.Count];
        private readonly TaskCompletionSource workersDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int workersRunning;
        private ExceptionDispatchInfo? failure;

        public async Task<TestRunSummary> ExecuteAsync()
        {
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            // The reports carry the run's start and end times.
            DateTimeOffset startedAt = timeProvider.GetUtcNow();
            if (options.Banner is { } banner)
                writer.Banner(banner);

            int workers = Math.Min(options.Workers, cases.Count);
            workersRunning = workers;
            if (workers == 0)
                workersDone.SetResult();
            for (int i = 0; i < workers; i++)
                new Thread(Work) { IsBackground = true, Name = $"darkraise-testing worker {i + 1}" }.Start();
            await workersDone.Task.ConfigureAwait(false);
            failure?.Throw();
            DateTimeOffset endedAt = timeProvider.GetUtcNow();

            TestResult[] finished = [.. results.Select(result => result!)];
            int passed = finished.Count(result => result.Outcome == TestOutcome.Passed);
            int failed = finished.Count(result => result.Outcome == TestOutcome.Failed);
            int skipped = finished.Count(result => result.Outcome == TestOutcome.Skipped);
            int notRun = finished.Count(result => result.Outcome == TestOutcome.NotRun);
            writer.Result(passed, failed, skipped, notRun);
            return new TestRunSummary(passed, failed, skipped, notRun, finished, EndedEarly: false, WriteFailed: false);
        }

        private void Work()
        {
            // A thread's flow is never suppressed when it starts, so the capture is never null.
            ExecutionContext baseline = ExecutionContext.Capture()!;
            try
            {
                while (scheduler.TryTake(out int index))
                {
                    try
                    {
                        results[index] = Execute(cases[index], baseline);
                    }
                    finally
                    {
                        scheduler.Release(index);
                    }
                }
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(exception), null);
                scheduler.Stop();
            }
            finally
            {
                if (Interlocked.Decrement(ref workersRunning) == 0)
                    workersDone.SetResult();
            }
        }

        private TestResult Execute(TestCase testCase, ExecutionContext baseline)
        {
            TestResult result;
            if (testCase.Skip is { } reason)
                result = new TestResult(testCase, TestOutcome.Skipped, TimeSpan.Zero, reason, "");
            else
            {
                // Each case runs on a fresh copy of the worker's starting context, so a culture or an ambient value
                // a body sets never reaches the next case.
                TestResult? invoked = null;
                ExecutionContext.Run(baseline.CreateCopy(), _ => invoked = Invoke(testCase), null);
                result = invoked!;
            }
            writer.End(result);
            return result;
        }

        private TestResult Invoke(TestCase testCase)
        {
            CaseOutput output = new();
            TestContext context = new(output, CancellationToken.None);
            TestContext.Enter(context);
            writer.Start(testCase);
            Exception? thrown = null;
            long before = timeProvider.GetTimestamp();
            try
            {
                testCase.Body(context).AsTask().GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                thrown = exception;
            }
            long after = timeProvider.GetTimestamp();
            TimeSpan duration = timeProvider.GetElapsedTime(before, after);
            return thrown switch
            {
                null => new TestResult(testCase, TestOutcome.Passed, duration, null, output.Text),
                SkipException skip => new TestResult(testCase, TestOutcome.Skipped, duration, skip.Message, output.Text),
                _ => new TestResult(testCase, TestOutcome.Failed, duration, FailureMessage(thrown), output.Text),
            };
        }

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

    private sealed class CaseOutput : ITestOutputHelper
    {
        private readonly Lock gate = new();
        private readonly StringBuilder text = new();

        public string Text
        {
            get
            {
                lock (gate)
                    return text.ToString();
            }
        }

        public void WriteLine(string message)
        {
            lock (gate)
                text.Append(message).Append('\n');
        }
    }
}
