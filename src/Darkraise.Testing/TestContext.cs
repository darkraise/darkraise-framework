namespace Darkraise.Testing;

/// <summary>The context of the running test.</summary>
public sealed class TestContext
{
    private static readonly AsyncLocal<TestContext?> CurrentContext = new();
    private static readonly TestContext Idle = new(new DiscardingOutput(), default);

    internal TestContext(ITestOutputHelper testOutputHelper, CancellationToken cancellationToken)
    {
        CancellationToken = cancellationToken;
        TestOutputHelper = testOutputHelper;
    }

    /// <summary>The context of the test running on this flow; outside a test, a context whose token is never cancelled and whose helper discards.</summary>
    public static TestContext Current => CurrentContext.Value ?? Idle;

    /// <summary>The token cancelled when the test should stop.</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>The helper that collects the test's output.</summary>
    public ITestOutputHelper TestOutputHelper { get; }

    private Dictionary<Type, object>? fixtures;

    internal void AddFixture(Type type, object value) => (fixtures ??= []).Add(type, value);

    /// <summary>Get the shared instance registered for this case by the generated registry.</summary>
    public T GetFixture<T>()
        where T : class =>
        fixtures is not null && fixtures.TryGetValue(typeof(T), out object? value)
            ? (T)value
            : throw new InvalidOperationException($"No fixture registered for {typeof(T)}");

    internal static void Enter(TestContext context) => CurrentContext.Value = context;

    private sealed class DiscardingOutput : ITestOutputHelper
    {
        public void WriteLine(string message) { }
    }
}
