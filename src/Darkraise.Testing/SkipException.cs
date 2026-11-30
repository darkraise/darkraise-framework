namespace Darkraise.Testing;

/// <summary>The exception that marks the running test as skipped.</summary>
/// <param name="reason">Why the test was skipped.</param>
public sealed class SkipException(string reason) : Exception(reason);
