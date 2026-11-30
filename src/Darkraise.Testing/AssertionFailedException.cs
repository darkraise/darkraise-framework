namespace Darkraise.Testing;

/// <summary>The exception an assertion throws when it fails.</summary>
/// <param name="message">The failure message, whose first line names the assertion.</param>
public sealed class AssertionFailedException(string message) : Exception(message);
