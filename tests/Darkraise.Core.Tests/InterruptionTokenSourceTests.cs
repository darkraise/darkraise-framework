using Darkraise;

namespace Darkraise.Tests;

public class InterruptionTokenSourceTests
{
    [Fact]
    public void Reset_AfterCancel_ExistingTokenRemainsUsable()
    {
        var source = new InterruptionTokenSource();
        var token = source.Token;

        source.Cancel();
        Assert.True(token.IsCancellationRequested);

        // Regression: Reset used to dispose the old CTS while outstanding tokens still
        // referenced it. IsCancellationRequested never threw on a disposed source, so the
        // assertion has to touch WaitHandle — that is what actually threw.
        source.Reset();

        Assert.True(token.IsCancellationRequested);
        token.Wait(10);
        Assert.True(token.CancellationToken.WaitHandle.WaitOne(0));
    }

    [Fact]
    public async Task Reset_WhileTokenIsWaiting_DoesNotThrow()
    {
        var source = new InterruptionTokenSource();
        var token = source.Token;
        Exception? captured = null;

        var waiter = Task.Run(() =>
        {
            try
            {
                token.Wait(2000);
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });

        source.Cancel();
        source.Reset();

        await waiter.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(captured);
    }

    [Fact]
    public void Reset_AfterCancel_NewTokenIsNotCancelled()
    {
        var source = new InterruptionTokenSource();
        var oldToken = source.Token;
        source.Cancel();

        source.Reset();

        Assert.False(source.Token.IsCancellationRequested);
        Assert.True(oldToken.IsCancellationRequested);
    }

    [Fact]
    public void Reset_WhenNotCancelled_KeepsSameToken()
    {
        var source = new InterruptionTokenSource();
        var token = source.Token;

        source.Reset();

        Assert.False(token.IsCancellationRequested);
        Assert.False(source.IsCancellationRequested);
    }

    [Fact]
    public async Task Cancel_during_a_pause_cancels_WaitForCancelOrPauseAsync()
    {
        using var source = new InterruptionTokenSource();
        try
        {
            _ = source.PauseAsync();
            var wait = source.Token.WaitForCancelOrPauseAsync();

            source.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.True(source.IsPaused);
        }
        finally
        {
            source.Resume();
        }
    }

    [Fact]
    public async Task Cancel_during_a_pause_makes_a_blocked_WaitForCancelOrPause_throw()
    {
        using var source = new InterruptionTokenSource();
        try
        {
            var pause = source.PauseAsync();
            var token = source.Token;
            var worker = Task.Run(() => token.WaitForCancelOrPause());
            await pause.WaitAsync(TimeSpan.FromSeconds(10));

            source.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally
        {
            source.Resume();
        }
    }

    [Fact]
    public async Task Cancel_during_a_pause_makes_a_blocked_Wait_return()
    {
        using var source = new InterruptionTokenSource();
        try
        {
            var pause = source.PauseAsync();
            var token = source.Token;
            var worker = Task.Run(() => token.Wait(5000));
            await pause.WaitAsync(TimeSpan.FromSeconds(10));

            source.Cancel();

            await worker.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            source.Resume();
        }
    }

    [Fact]
    public void WaitForResumeAsync_without_a_token_ignores_cancellation()
    {
        using (InlinePostContext.Install(out var context))
        {
            using var source = new InterruptionTokenSource();
            try
            {
                _ = source.PauseAsync();
                var wait = source.Token.WaitForResumeAsync();

                source.Cancel();

                Assert.Equal(1, context.Posts);
                Assert.False(wait.IsCompleted);

                source.Resume();

                Assert.True(wait.IsCompletedSuccessfully);
            }
            finally
            {
                source.Resume();
            }
        }
    }

    [Fact]
    public async Task Cancel_does_not_run_the_cancelled_waits_continuation()
    {
        using var source = new InterruptionTokenSource();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var token = source.Token;
        var released = false;
        _ = source.PauseAsync();
        try
        {
            async Task WaitAsync()
            {
                try
                {
                    await token.WaitForCancelOrPauseAsync();
                }
                catch (OperationCanceledException)
                {
                    started.Set();
                    released = release.Wait(TimeSpan.FromSeconds(10));
                }
            }

            var waiting = WaitAsync();
            source.Cancel();

            Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
            release.Set();
            await waiting.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(released);
        }
        finally
        {
            release.Set();
            source.Resume();
        }
    }
}
