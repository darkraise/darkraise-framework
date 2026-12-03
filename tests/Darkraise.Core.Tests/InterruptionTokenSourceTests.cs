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
}
