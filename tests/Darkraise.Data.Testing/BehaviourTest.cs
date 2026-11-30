namespace Darkraise.Data.Testing;

/// <summary>One behaviour test: a name, the method to run against a server, and the providers it applies to.</summary>
/// <param name="Providers">The providers the test runs against; empty means every provider.</param>
public sealed record BehaviourTest(
    string Name,
    Func<DatabaseServer, CancellationToken, Task> Run,
    IReadOnlyList<string> Providers
)
{
    public bool AppliesTo(DatabaseServer server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return Providers.Count == 0 || Providers.Contains(server.Provider);
    }
}
