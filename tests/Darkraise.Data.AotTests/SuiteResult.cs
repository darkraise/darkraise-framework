namespace Darkraise.Data.AotTests;

internal enum SuiteOutcome
{
    Passed,
    Failed,
    Skipped,
}

internal sealed record SuiteResult(string Name, SuiteOutcome Outcome, TimeSpan Duration, string? Message);
