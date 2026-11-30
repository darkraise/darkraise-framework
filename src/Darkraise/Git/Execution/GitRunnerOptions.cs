namespace Darkraise.Git.Execution;

public sealed class GitRunnerOptions
{
    public string? AskpassExecutable { get; init; }

    public string? AskpassPipeName { get; init; }

    public string? EditorExecutable { get; init; }

    public string? EditorPipeName { get; init; }

    public GitIsolation? Isolation { get; init; }

    // Null: the runner's own kill by parent id is the only containment.
    public IGitProcessContainment? Containment { get; init; }

    public IGitRunObserver? Observer { get; init; }

    // Null: every run starts at once, unlimited.
    public GitProcessScheduler? Scheduler { get; init; }

    // For background runs that must never open a sign-in window: Git Credential Manager's dialog ignores
    // GIT_TERMINAL_PROMPT, so the run also sets GCM_INTERACTIVE=never and credential.interactive=false, and empties
    // core.askPass.
    public bool NonInteractive { get; init; }
}

public sealed record GitIsolation(string HomeDirectory)
{
    public string UserName { get; init; } = "Darkraise Test";

    public string UserEmail { get; init; } = "test@darkraise.invalid";

    // "key=value" settings passed with -c after the fixed isolation settings, so a test can override them.
    public IReadOnlyList<string> ExtraConfig { get; init; } = [];
}

// OnStarted runs on the thread that launches git, which for a run that queued for a scheduler slot is a thread-pool
// thread, not the caller's; OnCompleted may run on any thread, so a UI observer marshals to its own. Exceptions are
// swallowed.
public interface IGitRunObserver
{
    void OnStarted(GitRunStarted run);

    void OnCompleted(GitRunCompleted run);
}

public sealed record GitRunStarted(
    string OperationId,
    string WorkingDirectory,
    IReadOnlyList<string> Arguments,
    DateTimeOffset StartedAt
);

public sealed record GitRunCompleted(
    string OperationId,
    int? ExitCode,
    bool Cancelled,
    TimeSpan Duration,
    string StandardError,
    string? StandardOutputPreview
);
