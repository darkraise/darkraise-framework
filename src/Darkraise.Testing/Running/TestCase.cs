namespace Darkraise.Testing.Running;

/// <summary>One test the runner can run: its identity, its scheduling constraints and its body.</summary>
public sealed class TestCase
{
    internal bool MethodResourcesOnly { get; init; }

    internal FixtureRegistration[]? Fixtures { get; init; }

    /// <summary>Run only when explicitly enabled.</summary>
    public bool Explicit { get; init; }

    /// <summary>The identifier, unique within a run.</summary>
    public required string Id { get; init; }

    /// <summary>The name printed for the test; <see langword="null"/> means the identifier.</summary>
    public string? DisplayName { get; init; }

    /// <summary>The group the test belongs to; two tests of one group never run at the same time.</summary>
    public string? Group { get; init; }

    /// <summary>The names of the resources the test holds while it runs; two tests sharing one never run at the same time.</summary>
    public IReadOnlyList<string> Resources { get; init; } = [];

    /// <summary>Whether the test runs after every other test, with nothing running beside it.</summary>
    public bool RunsAlone { get; init; }

    /// <summary>The test's traits, as name and value pairs.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Traits { get; init; } = [];

    /// <summary>The test's own time limit; <see langword="null"/> means the run's default.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Why the test is skipped; <see langword="null"/> means it runs.</summary>
    public string? Skip { get; init; }

    /// <summary>Where the test is declared; <see langword="null"/> when the case was not generated from a method.</summary>
    public TestSource? Source { get; init; }

    /// <summary>The test's body, given the context of the running test.</summary>
    public required Func<TestContext, ValueTask> Body { get; init; }
}
