using System.Globalization;
using Darkraise.Data.Testing;

namespace Darkraise.Data.AotTests;

internal static class SuiteHost
{
    private const string AnnouncementName = "Announcement_is_usable";
    private const string SuiteName = "Behaviour_suite";

    public static async Task<int> RunAsync(
        IReadOnlyList<string> arguments,
        DatabaseAnnouncement announcement,
        IReadOnlyList<BehaviourTest> tests,
        TimeSpan limit,
        TextWriter output,
        TextWriter error,
        Func<DateTimeOffset> clock,
        CancellationToken cancellation = default
    )
    {
        ArgumentNullException.ThrowIfNull(announcement);
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(clock);

        SuiteArguments? parsed = SuiteArguments.Parse(arguments);
        if (parsed is null)
        {
            error.Write(SuiteArguments.Usage + "\n");
            return 2;
        }

        clock();
        List<SuiteResult> results = [];
        output.Write(Invariant($"darkraise-data-tests: tests {tests.Count}, servers {announcement.Servers.Count}\n"));

        DateTimeOffset before = clock();
        (SuiteOutcome outcome, string? message) = AnnouncementOutcome(announcement);
        results.Add(Report(output, new SuiteResult(AnnouncementName, outcome, clock() - before, message)));

        foreach (BehaviourRow row in BehaviourRows.For(announcement, tests))
        {
            string name = row.Test == "-" ? SuiteName : $"{row.Test}({row.Server})";
            before = clock();
            (outcome, message) = await RowOutcomeAsync(row, announcement, tests, limit, cancellation).ConfigureAwait(false);
            results.Add(Report(output, new SuiteResult(name, outcome, clock() - before, message)));
        }

        int passed = results.Count(result => result.Outcome == SuiteOutcome.Passed);
        int failed = results.Count(result => result.Outcome == SuiteOutcome.Failed);
        int skipped = results.Count - passed - failed;
        output.Write(Invariant($"result: {passed} passed, {failed} failed, {skipped} skipped\n"));
        bool tooFew = passed + failed < parsed.MinimumExpectedTests;
        if (tooFew)
            output.Write(Invariant($"ran {passed + failed} tests, expected at least {parsed.MinimumExpectedTests}\n"));
        return failed > 0 || tooFew ? 1 : 0;
    }

    private static (SuiteOutcome, string?) AnnouncementOutcome(DatabaseAnnouncement announcement)
    {
        if (!announcement.Announced)
            return (SuiteOutcome.Skipped, DatabaseServers.NotAnnounced);
        if (announcement.Problems.Count > 0)
            return (SuiteOutcome.Failed, string.Join("\n", announcement.Problems));
        return (SuiteOutcome.Passed, null);
    }

    private static async Task<(SuiteOutcome, string?)> RowOutcomeAsync(
        BehaviourRow row,
        DatabaseAnnouncement announcement,
        IReadOnlyList<BehaviourTest> tests,
        TimeSpan limit,
        CancellationToken cancellation
    )
    {
        if (row.Skip is not null)
            return (SuiteOutcome.Skipped, row.Skip);
        if (row.Fail is not null)
            return (SuiteOutcome.Failed, row.Fail);
        BehaviourTest test = tests.First(test => test.Name == row.Test);
        DatabaseServer server = announcement.Servers.First(server => server.Id == row.Server);
        try
        {
            await BehaviourRunner.RunAsync(test, server, limit, cancellation).ConfigureAwait(false);
            return (SuiteOutcome.Passed, null);
        }
        catch (BehaviourFailedException failure)
        {
            return (SuiteOutcome.Failed, failure.Message);
        }
        catch (Exception exception)
        {
            return (SuiteOutcome.Failed, $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    private static SuiteResult Report(TextWriter output, SuiteResult result)
    {
        string seconds = result.Duration.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture);
        switch (result.Outcome)
        {
            case SuiteOutcome.Passed:
                output.Write($"pass {result.Name} {seconds} s\n");
                break;
            case SuiteOutcome.Failed:
                output.Write($"FAIL {result.Name} {seconds} s\n");
                foreach (string line in (result.Message ?? "").Split('\n'))
                    output.Write($"  {(line.EndsWith('\r') ? line[..^1] : line)}\n");
                break;
            default:
                output.Write($"skip {result.Name} {result.Message}\n");
                break;
        }
        return result;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
