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

    /// <summary>
    /// Returns a task that completes when the pause ends. It does not observe cancellation: a cancel during the pause
    /// leaves it waiting for the resume. <see cref="WaitForCancelOrPauseAsync"/> is the wait that ends on a cancel.
    /// </summary>
    public readonly Task WaitForResumeAsync()
    {
        return pauseToken.WaitForResumeAsync();
    }

    /// <summary>
    /// Throws <see cref="OperationCanceledException"/> when cancellation was requested; otherwise returns a task that
    /// completes when the pause ends and is cancelled when cancellation is requested during the pause.
    /// </summary>
    public readonly Task WaitForCancelOrPauseAsync()
    {
        ThrowIfCancellationRequested();
        return pauseToken.WaitForResumeAsync(cancellationToken);
    }

    /// <summary>
    /// Blocks while the source is paused. Throws <see cref="OperationCanceledException"/> when cancellation was
    /// requested before the call or is requested during the pause.
    /// </summary>
    public readonly void WaitForCancelOrPause()
    {
        ThrowIfCancellationRequested();
        var token = pauseToken;
        var cancellation = cancellationToken;
        Task.Run(() => token.WaitForResumeAsync(cancellation)).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Waits <paramref name="milliseconds"/>, or less when cancellation is requested. A wait longer than one second
    /// also stops while the source is paused, and returns when cancellation is requested during the pause.
    /// </summary>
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
        var cancellation = cancellationToken;
        do
        {
            try
            {
                Task.Run(() => token.WaitForResumeAsync(cancellation)).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                return;
            }

            cancellationToken.WaitHandle.WaitOne(waitStep);
            elapsed += waitStep;
        } while (elapsed < milliseconds && !IsCancellationRequested);
    }

    public static int GetSleepPeriod(int milliseconds)
    {
        return milliseconds <= 500 ? 10
            : milliseconds <= 3000 ? 100
            : milliseconds <= 60000 ? 500
            : 1000;
    }
}
