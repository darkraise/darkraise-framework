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
            IncludeExplicit = options.IncludeExplicit,
            FailFast = options.FailFast,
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
            JournalCause(summary, tracker, options.JournalPath) is { } cause
                ? "cannot open the journal " + options.JournalPath + ": " + cause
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

    // The journal opens before any case starts, so its failure is the first one and names its path:
    // "cannot write <path>: <message>". The journal message keeps only <message>.
    private static string? JournalCause(TestRunSummary summary, Tracker tracker, string? journal)
    {
        string prefix = "cannot write " + journal + ": ";
        return
            journal is not null
            && !tracker.ObservedAny
            && summary.WriteFailure is { } failure
            && failure.StartsWith(prefix, StringComparison.Ordinal)
            ? failure[prefix.Length..]
            : null;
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
