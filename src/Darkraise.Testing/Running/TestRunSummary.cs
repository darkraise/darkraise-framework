namespace Darkraise.Testing.Running;

/// <summary>What a run did.</summary>
/// <param name="Passed">The number of passed tests.</param>
/// <param name="Failed">The number of failed tests.</param>
/// <param name="Skipped">The number of skipped tests.</param>
/// <param name="NotRun">The number of tests that did not run to an end.</param>
/// <param name="Results">One result per test, in the order the tests were given.</param>
/// <param name="EndedEarly">Whether the run ended before every test had ended.</param>
/// <param name="WriteFailed">Whether the journal or a report could not be written.</param>
public sealed record TestRunSummary(
    int Passed,
    int Failed,
    int Skipped,
    int NotRun,
    IReadOnlyList<TestResult> Results,
    bool EndedEarly,
    bool WriteFailed
)
{
    /// <summary>Why the run ended before every test had ended; <see langword="null"/> when it did not.</summary>
    public string? EndReason { get; init; }

    /// <summary>
    /// The first failure to write the journal or a report, as <c>cannot write &lt;path&gt;: &lt;message&gt;</c>;
    /// <see langword="null"/> when every write succeeded.
    /// </summary>
    public string? WriteFailure { get; init; }
}
