namespace Darkraise.Testing.Running;

/// <summary>How a test ended.</summary>
public enum TestOutcome
{
    /// <summary>The body returned.</summary>
    Passed,

    /// <summary>The body threw, or ran past its time limit.</summary>
    Failed,

    /// <summary>The test was skipped.</summary>
    Skipped,

    /// <summary>The test did not run to an end.</summary>
    NotRun,
}
