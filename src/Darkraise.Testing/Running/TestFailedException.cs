namespace Darkraise.Testing.Running;

/// <summary>An exception whose message is a test's whole failure message, printed without a stack trace.</summary>
/// <param name="message">The failure message.</param>
public sealed class TestFailedException(string message) : Exception(message);
