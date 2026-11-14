using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Git.Branching;

public static partial class GitBranching
{
    // Commits the resolved step and carries on. The runner's GIT_EDITOR=true accepts git's prepared message, so no
    // editor opens. Bisect has no continue (GitBisect marks commits); None has nothing to continue.
    public static Task<GitOperationResult> ContinueAsync(
        GitRunner runner,
        RepositoryLayout layout,
        OperationKind kind,
        CancellationToken cancellationToken = default
    )
    {
        string[] arguments = kind switch
        {
            OperationKind.Merge => ["merge", "--continue"],
            OperationKind.Rebase => ["rebase", "--continue"],
            OperationKind.CherryPick => ["cherry-pick", "--continue"],
            OperationKind.Revert => ["revert", "--continue"],
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Only a merge, rebase, cherry-pick or revert continues."
            ),
        };
        return WriteAsync(runner, layout, arguments, cancellationToken);
    }

    public static Task<GitOperationResult> AbortAsync(
        GitRunner runner,
        RepositoryLayout layout,
        OperationKind kind,
        CancellationToken cancellationToken = default
    ) => GitOperationControl.AbortAsync(runner, layout, kind, cancellationToken);

    // Drops the step that stopped and carries on with the rest. A merge has no steps to skip.
    public static Task<GitOperationResult> SkipAsync(
        GitRunner runner,
        RepositoryLayout layout,
        OperationKind kind,
        CancellationToken cancellationToken = default
    )
    {
        string[] arguments = kind switch
        {
            OperationKind.Rebase => ["rebase", "--skip"],
            OperationKind.CherryPick => ["cherry-pick", "--skip"],
            OperationKind.Revert => ["revert", "--skip"],
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only a rebase, cherry-pick or revert skips a step."),
        };
        return WriteAsync(runner, layout, arguments, cancellationToken);
    }
}
