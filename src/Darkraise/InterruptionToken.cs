using System.Threading;
using System.Threading.Tasks;

namespace Darkraise;

public readonly struct InterruptionToken(CancellationTokenSource cancellationTokenSource, PauseTokenSource pauseTokenSource)
{
    private readonly CancellationToken cancellationToken = cancellationTokenSource.Token;
    private readonly PauseToken pauseToken = pauseTokenSource.Token;

    public bool IsCancellationRequested => cancellationToken.IsCancellationRequested;
    public CancellationToken CancellationToken => cancellationToken;

    public readonly void ThrowIfCancellationRequested()
    {
        cancellationToken.ThrowIfCancellationRequested();
    }

    public readonly Task WaitForResumeAsync()
    {
        return pauseToken.WaitForResumeAsync();
    }

    public readonly Task WaitForCancelOrPauseAsync()
    {
        ThrowIfCancellationRequested();
        return WaitForResumeAsync();
    }

    public readonly void WaitForCancelOrPause()
    {
        ThrowIfCancellationRequested();
        var token = pauseToken;
        Task.Run(() => token.WaitForResumeAsync()).GetAwaiter().GetResult();
    }

    public void Wait(int milliseconds)
    {
        var allowPause = milliseconds > 1000;
        if (!allowPause)
        {
             cancellationToken.WaitHandle.WaitOne(milliseconds);
            return;
        }
        int elapsed = 0;
        var waitStep = GetSleepPeriod(milliseconds);
        var token = pauseToken;
        do
        {
            Task.Run(() => token.WaitForResumeAsync()).GetAwaiter().GetResult();
             cancellationToken.WaitHandle.WaitOne(waitStep);
            elapsed += waitStep;
        } while (elapsed < milliseconds && !IsCancellationRequested);
    }

    public static int GetSleepPeriod(int milliseconds)
    {
        return milliseconds <= 500
            ? 10
            : milliseconds <= 3000
                ? 100
                : milliseconds <= 60000
                    ? 500
                    : 1000;
    }
}
