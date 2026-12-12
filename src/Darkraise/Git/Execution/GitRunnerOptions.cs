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

    // Null turns the limit off for this runner. A helper handler (askpass, editor) runs git only through such a runner:
    // the git waiting on the handler holds a slot, so a scheduled run from the handler could wait on it forever.
    public GitProcessScheduler? Scheduler { get; init; } = GitProcessScheduler.Shared;

    // For background runs that must never open a sign-in window: Git Credential Manager's dialog ignores
    // GIT_TERMINAL_PROMPT, so the run also sets GCM_INTERACTIVE=never and credential.interactive=false, and empties
    // core.askPass. Writes through such a runner are not Interactive, and without a lane its runs are Background.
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
)
{
    public GitRunStopReason StopReason { get; init; }
}

// Why a run ended before git did by itself. Budget: the consumer of RunStreamingAsync had enough, which Cancelled reports
// as true when git was still running. Cancelled: every other run whose Cancelled is true.
public enum GitRunStopReason
{
    None,
    Budget,
    Cancelled,
}
