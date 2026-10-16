namespace Darkraise.Git.Execution;

public sealed class GitRunnerOptions
{
    public string? AskpassExecutable { get; init; }

    public string? AskpassPipeName { get; init; }

    public GitIsolation? Isolation { get; init; }

    // Null: the runner's own kill by parent id is the only containment.
    public IGitProcessContainment? Containment { get; init; }
}

public sealed record GitIsolation(string HomeDirectory)
{
    public string UserName { get; init; } = "Darkraise Test";

    public string UserEmail { get; init; } = "test@darkraise.invalid";
}
