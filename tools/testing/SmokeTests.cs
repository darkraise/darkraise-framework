// smoke.py checks these markers after the runner has disposed its last fixture.
[assembly: AssemblyFixture(typeof(RunState))]

public sealed class RunState : IDisposable
{
    public RunState() => Console.WriteLine("@+run");

    public void Dispose() => Console.WriteLine("@-run");
}

public sealed class GroupState : IDisposable
{
    public GroupState() => Console.WriteLine("@+group");

    public void Dispose() => Console.WriteLine("@-group");
}

public sealed class LocalState : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await Task.Yield();
        Console.WriteLine("@+local");
    }

    public ValueTask DisposeAsync()
    {
        Console.WriteLine("@-local");
        return default;
    }
}

[CollectionDefinition("shared")]
public sealed class Shared : ICollectionFixture<GroupState>;

public sealed class ExtraRows : List<object[]>
{
    public ExtraRows() => Add([3]);
}

[Collection("shared")]
public sealed class Data : IClassFixture<LocalState>
{
    public Data(RunState run, GroupState group, LocalState local)
    {
        Assert.NotNull(run);
        Assert.NotNull(group);
        Assert.NotNull(local);
    }

    public static async IAsyncEnumerable<TheoryDataRow<int>> ValuesFrom(int start)
    {
        await Task.Yield();
        yield return new(start);
        yield return new(start + 1) { Key = "async", Traits = [new("Row", "async")] };
    }

    [Theory, MemberData(nameof(ValuesFrom), 1), ClassData(typeof(ExtraRows))]
    public void Rows(int value) => Console.WriteLine($"@row{value}");

    [Theory, CombinatorialData]
    public void Matrix([Values(1, 2)] int number, [Values("a", "b")] string letter) => Console.WriteLine($"@{number}{letter}");
}

[Collection("shared")]
public sealed class Policies
{
    private static int attempts;
    private bool used;

    public Policies(RunState run, GroupState group)
    {
        Assert.NotNull(run);
        Assert.NotNull(group);
    }

    [Fact(Retry = 1, Repeat = 2), Resource("counter")]
    public void Retry()
    {
        Assert.False(used);
        used = true;
        Console.WriteLine($"@attempt{++attempts}");
        if (attempts == 1)
            Assert.Fail("Retry this attempt");
    }

    public static bool Offline => true;

    [Fact(SkipWhen = nameof(Offline), Skip = "offline")]
    public void Conditional() => Assert.Fail("Condition ignored");

    [Fact(Explicit = true)]
    public void OptIn() => Console.WriteLine("@explicit");

    [Fact]
    public void Checks()
    {
        PropertyCheck.Check(r => r.Next(10), n => Assert.InRange(n, 0, 9), seed: 1, iterations: 8);
        Assert.Snapshot("sample\r\n", "sample\n");
        Assert.Throws<AssertionFailedException>(() => Assert.Snapshot("before", "after"));
    }
}
