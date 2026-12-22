namespace Darkraise;

public readonly struct PauseToken(PauseTokenSource source)
{
    private readonly PauseTokenSource source = source;

    public bool IsPaused => source?.IsPaused == true;

    /// <summary>
    /// Returns a task that completes when the source is resumed, or a completed task when it is not paused. Reaching
    /// this wait completes the pending <see cref="PauseTokenSource.PauseAsync"/>. The wait observes no cancellation.
    /// </summary>
    public Task WaitForResumeAsync()
    {
        return IsPaused ? source.WaitForResumeAsync() : PauseTokenSource.CompletedTask;
    }

    /// <summary>
    /// Returns a task that completes when the source is resumed, or a completed task when it is not paused; the task is
    /// cancelled with <paramref name="cancellationToken"/> when that token is cancelled first. A token that is already
    /// cancelled returns a cancelled task at once and completes no pending <see cref="PauseTokenSource.PauseAsync"/>.
    /// </summary>
    public Task WaitForResumeAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        return IsPaused ? source.WaitForResumeAsync(cancellationToken) : PauseTokenSource.CompletedTask;
    }
}
