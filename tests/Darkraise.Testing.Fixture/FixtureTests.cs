namespace Darkraise.Testing.Fixture;

[Trait("Kind", "pass")]
public class Kind01Pass
{
    [Fact]
    public void First() => Assert.True(true);

    [Fact]
    public void Second() => Assert.Equal(2, 1 + 1);

    [Fact]
    public void Third() => Assert.NotNull("x");
}

[Trait("Kind", "fail")]
public class Kind02Fail
{
    [Fact]
    public void Fails() => Assert.Equal(1, 2);
}

[Trait("Kind", "skip")]
public class Kind03Skip
{
    [Fact(Skip = "skipped by its attribute")]
    public void ByAttribute() { }

    [Fact]
    public void ByAssert() => Assert.Skip("skipped by Assert.Skip");
}

[Trait("Kind", "cancel")]
public class Kind04Cancel
{
    [Fact(Timeout = 1000)]
    public async Task AwaitsItsToken() => await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
}

[Trait("Kind", "block")]
public class Kind05Block
{
    [Fact(Timeout = 1000)]
    public void BlocksForEver() => Never.Wait();

    internal static readonly ManualResetEventSlim Never = new();
}

[Trait("Kind", "block-foreground")]
public class Kind06BlockForeground
{
    [Fact(Timeout = 1000)]
    public void BlocksWithAForegroundThread()
    {
        new Thread(() => Kind05Block.Never.Wait()) { IsBackground = false }.Start();
        Kind05Block.Never.Wait();
    }
}

[Trait("Kind", "failfast")]
public class Kind07FailFast
{
    [Fact]
    public void FailsFast()
    {
        // Windows can block FailFast on an interactive "Unknown Hard Error" dialog. Exit the fixture
        // before the runner can write the end event. Unix still exercises a real fail-fast crash.
        if (OperatingSystem.IsWindows())
            Environment.Exit(42);
        Environment.FailFast("the fixture fails fast");
    }
}

[Trait("Kind", "slow")]
public class Kind08Slow
{
    [Fact]
    public async Task AwaitsItsTokenForAMinute() =>
        await Task.Delay(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
}

[Trait("Kind", "after")]
public class Kind10After
{
    [Fact]
    public void First() => Assert.True(true);

    [Fact]
    public void Second() => Assert.True(true);

    [Fact]
    public void Third() => Assert.True(true);
}
