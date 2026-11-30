namespace Darkraise.Data.Testing;

/// <summary>A behaviour test's failure, thrown by <see cref="Check"/> so that the library needs no test framework.</summary>
public sealed class BehaviourFailedException(string message) : Exception(message);
