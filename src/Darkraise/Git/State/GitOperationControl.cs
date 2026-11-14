using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.State;

// Ends the operation OperationStateReader reports, restoring the branch and work tree from before it started.
public static class GitOperationControl
{
    public static async Task<GitOperationResult> AbortAsync(
        GitRunner runner,
        RepositoryLayout layout,
        OperationKind kind,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        string[] arguments = kind switch
        {
            OperationKind.Merge => ["merge", "--abort"],
            OperationKind.Rebase => ["rebase", "--abort"],
            OperationKind.CherryPick => ["cherry-pick", "--abort"],
            OperationKind.Revert => ["revert", "--abort"],
            OperationKind.Bisect => ["bisect", "reset"],
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "There is no operation to abort."),
        };
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false }, cancellationToken)
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
