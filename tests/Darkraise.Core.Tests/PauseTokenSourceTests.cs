using Darkraise;

namespace Darkraise.Tests;

public class PauseTokenSourceTests
{
    [Fact]
    public async Task PauseAsync_CompletesOnceWaiterArrives()
    {
        var source = new PauseTokenSource();

        var pauseTask = source.PauseAsync();
        Assert.True(source.IsPaused);

        var waiterTask = source.Token.WaitForResumeAsync();
        await pauseTask;
    }

    [Fact]
    public async Task Resume_ReleasesAllConcurrentWaiters()
    {
        var source = new PauseTokenSource();
        var pauseTask = source.PauseAsync();

        var waiter1 = source.Token.WaitForResumeAsync();
        var waiter2 = source.Token.WaitForResumeAsync();
        var waiter3 = source.Token.WaitForResumeAsync();
        await pauseTask;

        source.Resume();

        await Task.WhenAll(waiter1, waiter2, waiter3);
        Assert.False(source.IsPaused);
    }

    [Fact]
    public async Task PauseAsync_AfterAcknowledgedPause_DoesNotThrow()
    {
        var source = new PauseTokenSource();
        var firstPause = source.PauseAsync();
        var waiter = source.Token.WaitForResumeAsync();
        await firstPause;

        // Regression: this previously threw NullReferenceException because the
        // acknowledged response TCS had been consumed and nulled out.
        await source.PauseAsync();

        Assert.True(source.IsPaused);
        source.Resume();
        await waiter;
    }

    [Fact]
    public void WaitForResumeAsync_WhenNotPaused_ReturnsCompletedTask()
    {
        var source = new PauseTokenSource();

        var task = source.Token.WaitForResumeAsync();

        Assert.True(task.IsCompletedSuccessfully);
    }

    [Fact]
    public void Resume_WhenNotPaused_IsNoOp()
    {
        var source = new PauseTokenSource();

        source.Resume();

        Assert.False(source.IsPaused);
    }
}
