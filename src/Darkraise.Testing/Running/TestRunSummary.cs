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
);
