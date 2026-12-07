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

    [Fact]
    public async Task PauseAsync_completes_when_resumed_before_any_worker_waits()
    {
        var source = new PauseTokenSource();
        var pause = source.PauseAsync();

        source.Resume();

        await pause.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(pause.IsCompletedSuccessfully);
    }

    [Fact]
    public void PauseAsync_after_a_resume_starts_a_new_pause()
    {
        using (InlinePostContext.Install(out _))
        {
            var source = new PauseTokenSource();

            var first = source.PauseAsync();
            source.Resume();
            var second = source.PauseAsync();

            Assert.True(first.IsCompletedSuccessfully);
            Assert.NotSame(first, second);
            Assert.False(second.IsCompleted);
            Assert.True(source.IsPaused);

            _ = source.Token.WaitForResumeAsync();

            Assert.True(second.IsCompletedSuccessfully);

            source.Resume();
            var third = source.PauseAsync();
            source.Resume();

            Assert.True(third.IsCompletedSuccessfully);
        }
    }

    [Fact]
    public void A_wait_with_a_token_is_cancelled_while_paused()
    {
        using (InlinePostContext.Install(out _))
        {
            var source = new PauseTokenSource();
            using var cts = new CancellationTokenSource();
            var pause = source.PauseAsync();

            var wait = source.Token.WaitForResumeAsync(cts.Token);

            Assert.True(pause.IsCompletedSuccessfully);
            Assert.False(wait.IsCompleted);

            cts.Cancel();

            Assert.True(wait.IsCanceled);
            var error = Assert.ThrowsAny<OperationCanceledException>(() => wait.GetAwaiter().GetResult());
            Assert.Equal(cts.Token, error.CancellationToken);
            Assert.True(source.IsPaused);
        }
    }

    [Fact]
    public void A_wait_whose_token_is_already_cancelled_acknowledges_nothing()
    {
        using (InlinePostContext.Install(out var context))
        {
            var source = new PauseTokenSource();
            var pause = source.PauseAsync();

            var wait = source.Token.WaitForResumeAsync(new CancellationToken(canceled: true));

            Assert.True(wait.IsCanceled);
            Assert.Equal(0, context.Posts);
            Assert.False(pause.IsCompleted);
        }
    }

    [Fact]
    public void A_wait_with_a_token_on_a_source_that_is_not_paused()
    {
        using var live = new CancellationTokenSource();
        var cancelled = new CancellationToken(canceled: true);

        foreach (var token in new[] { new PauseTokenSource().Token, default(PauseToken) })
        {
            Assert.True(token.WaitForResumeAsync(cancelled).IsCanceled);
            Assert.True(token.WaitForResumeAsync(live.Token).IsCompletedSuccessfully);
        }
    }

    [Fact]
    public void A_cancelled_wait_releases_no_other_waiter()
    {
        using (InlinePostContext.Install(out var context))
        {
            var source = new PauseTokenSource();
            using var cts1 = new CancellationTokenSource();
            using var cts3 = new CancellationTokenSource();
            _ = source.PauseAsync();

            var w1 = source.Token.WaitForResumeAsync(cts1.Token);
            var w2 = source.Token.WaitForResumeAsync();
            var w3 = source.Token.WaitForResumeAsync(cts3.Token);

            Assert.Equal(1, context.Posts);

            cts1.Cancel();

            Assert.True(w1.IsCanceled);
            Assert.Equal(2, context.Posts);
            Assert.False(w2.IsCompleted);
            Assert.False(w3.IsCompleted);

            source.Resume();

            Assert.True(w2.IsCompletedSuccessfully);
            Assert.True(w3.IsCompletedSuccessfully);
            Assert.Equal(4, context.Posts);

            cts3.Cancel();

            Assert.True(w3.IsCompletedSuccessfully);
            Assert.Equal(4, context.Posts);
        }
    }
}
