namespace Darkraise.Testing;

/// <summary>A test class initialized after construction and disposed after its test, both asynchronously.</summary>
public interface IAsyncLifetime : IAsyncDisposable
{
    /// <summary>Runs after the constructor and before the test.</summary>
    /// <returns>A task that completes when the instance is ready.</returns>
    ValueTask InitializeAsync();
}
