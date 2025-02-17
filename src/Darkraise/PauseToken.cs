namespace Darkraise;

public readonly struct PauseToken(PauseTokenSource source)
{
    private readonly PauseTokenSource source = source;

    public bool IsPaused => source?.IsPaused == true;

    public Task WaitForResumeAsync()
    {
        return IsPaused ? source.WaitForResumeAsync() : PauseTokenSource.completedTask;
    }
}
