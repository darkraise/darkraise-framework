using Darkraise.Git.Execution;

namespace Darkraise.Git.Errors;

public enum GitErrorKind
{
    None,
    AuthenticationFailed,
    Conflict,
    IndexLocked,
    NonFastForward,
    DubiousOwnership,
    HookFailed,
    SigningFailed,
    FileLocked,
    FilenameTooLong,
    NetworkFailure,
    NothingToCommit,
    Unknown,
}

public sealed record GitOperationResult(GitRunResult Run, GitErrorKind Error)
{
    public bool Success => Error == GitErrorKind.None;

    public static GitOperationResult From(GitRunResult run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return new GitOperationResult(run, GitErrorClassifier.Classify(run));
    }
}
