namespace Darkraise.Testing.Running;

/// <summary>The result of one test.</summary>
/// <param name="Case">The test.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Duration">How long its body ran.</param>
/// <param name="Message">The failure message or the skip reason; <see langword="null"/> for a passed test.</param>
/// <param name="Output">What the test wrote through its output helper.</param>
public sealed record TestResult(TestCase Case, TestOutcome Outcome, TimeSpan Duration, string? Message, string Output)
{
    /// <summary>
    /// Whether the test failed because it ran past its time limit. The journal does not record it, so a result rebuilt
    /// from a journal (<c>--report-from</c>) reads <see langword="false"/>.
    /// </summary>
    public bool TimedOut { get; init; }
}
