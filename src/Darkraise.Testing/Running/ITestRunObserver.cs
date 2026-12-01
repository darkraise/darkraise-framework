namespace Darkraise.Testing.Running;

/// <summary>
/// Sees each test start and end, in the order the run reports them. The runner calls it synchronously under its own
/// lock, so an implementation must return quickly and never block; an exception it throws fails the run. When the
/// journal cannot be opened no test runs, and the observer gets neither call for any case.
/// </summary>
public interface ITestRunObserver
{
    /// <summary>Called as a test starts, right after its start is reported; a skipped test never starts.</summary>
    /// <param name="testCase">The test that starts.</param>
    void OnStarted(TestCase testCase);

    /// <summary>Called as a test ends, right after its result is reported.</summary>
    /// <param name="result">The test's result.</param>
    void OnEnded(TestResult result);
}
