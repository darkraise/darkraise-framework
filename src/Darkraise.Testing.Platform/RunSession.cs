using Darkraise.Testing.Running;
using Microsoft.Testing.Platform.Extensions.Messages;

namespace Darkraise.Testing.Platform;

internal sealed class RunSession(
    Func<
        IReadOnlyList<TestCase>,
        TestRunOptions,
        TextWriter,
        TextWriter,
        TimeProvider,
        CancellationToken,
        Task<TestRunSummary>
    > run
)
{
    public RunSession()
        : this(TestRunner.RunAsync) { }

    public bool Trx { get; init; }

    public async Task<SessionOutcome> RunAsync(
        IReadOnlyList<TestCase> selected,
        TestRunOptions options,
        NodePublisher publisher,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(publisher);
        Tracker tracker = new(publisher, Trx);
        TestRunOptions observed = new()
        {
            Workers = options.Workers,
            DefaultTimeout = options.DefaultTimeout,
            Verbose = options.Verbose,
            JournalPath = options.JournalPath,
            ResultsPath = options.ResultsPath,
            JUnitPath = options.JUnitPath,
            ProgramName = options.ProgramName,
            Banner = options.Banner,
            Observer = tracker,
        };

        TestRunSummary summary;
        try
        {
            summary = await run(selected, observed, TextWriter.Null, error, TimeProvider.System, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            foreach (TestCase testCase in selected.Where(testCase => !tracker.HasEnded(testCase.Id)))
                publisher.Enqueue(Errored(testCase, exception));
            await CompleteAsync(publisher).ConfigureAwait(false);
            return new SessionOutcome(false, "the runner failed: " + exception.Message, ForceExit: true);
        }

        string? publishFailure = await CompleteAsync(publisher).ConfigureAwait(false);
        string? message =
            summary.WriteFailed && !tracker.ObservedAny && options.JournalPath is { } journal
                ? "cannot open the journal " + journal + ": " + Cause(summary.WriteFailure, journal)
            : summary.EndedEarly && !cancellationToken.IsCancellationRequested ? "the run ended early: " + summary.EndReason
            : summary.WriteFailure ?? publishFailure;
        return new SessionOutcome(message is null, message, summary.EndedEarly);
    }

    private static async Task<string?> CompleteAsync(NodePublisher publisher)
    {
        try
        {
            await publisher.CompleteAsync().ConfigureAwait(false);
            return null;
        }
        catch (Exception exception)
        {
            return "cannot publish a result: " + exception.Message;
        }
    }

    // WriteFailure reads "cannot write <path>: <message>"; the journal message keeps only <message>.
    private static string Cause(string? writeFailure, string path)
    {
        string prefix = "cannot write " + path + ": ";
        return writeFailure is null ? ""
            : writeFailure.StartsWith(prefix, StringComparison.Ordinal) ? writeFailure[prefix.Length..]
            : writeFailure;
    }

    private static TestNode Errored(TestCase testCase, Exception exception) =>
        new()
        {
            Uid = testCase.Id,
            DisplayName = testCase.DisplayName ?? testCase.Id,
            Properties = new PropertyBag(new ErrorTestNodeStateProperty(exception, "the runner failed: " + exception.Message)),
        };

    private sealed class Tracker(NodePublisher publisher, bool trx) : ITestRunObserver
    {
        private readonly HashSet<string> ended = new(StringComparer.Ordinal);
        private bool observedAny;

        public bool ObservedAny
        {
            get
            {
                lock (ended)
                    return observedAny;
            }
        }

        public bool HasEnded(string id)
        {
            lock (ended)
                return ended.Contains(id);
        }

        public void OnStarted(TestCase testCase)
        {
            lock (ended)
                observedAny = true;
            publisher.Enqueue(
                new TestNode
                {
                    Uid = testCase.Id,
                    DisplayName = testCase.DisplayName ?? testCase.Id,
                    Properties = new PropertyBag(InProgressTestNodeStateProperty.CachedInstance),
                }
            );
        }

        public void OnEnded(TestResult result)
        {
            lock (ended)
            {
                observedAny = true;
                ended.Add(result.Case.Id);
            }
            publisher.Enqueue(NodeMapping.Final(result, trx));
        }
    }
}
