using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Branching;

public static partial class GitBranching
{
    // shas are applied in the order given; an entry may be a range ("a..b"), which git applies oldest first.
    public static Task<GitOperationResult> CherryPickAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> shas,
        bool noCommit,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, CherryPickArguments(shas, noCommit), cancellationToken);

    // The command CherryPickAsync runs.
    public static IReadOnlyList<string> CherryPickArguments(IReadOnlyList<string> shas, bool noCommit)
    {
        RequireCommits(shas);
        var arguments = new List<string> { "cherry-pick" };
        if (noCommit)
            arguments.Add("--no-commit");
        arguments.Add("--end-of-options");
        arguments.AddRange(shas);
        return arguments;
    }

    // Reverts in the order given, so pass the newest commit first to undo a run of commits.
    public static Task<GitOperationResult> RevertAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> shas,
        bool noCommit,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, RevertArguments(shas, noCommit), cancellationToken);

    // The command RevertAsync runs.
    public static IReadOnlyList<string> RevertArguments(IReadOnlyList<string> shas, bool noCommit)
    {
        RequireCommits(shas);
        var arguments = new List<string> { "revert", "--no-edit" };
        if (noCommit)
            arguments.Add("--no-commit");
        arguments.Add("--end-of-options");
        arguments.AddRange(shas);
        return arguments;
    }

    private static void RequireCommits(IReadOnlyList<string> shas)
    {
        ArgumentNullException.ThrowIfNull(shas);
        if (shas.Count == 0)
            throw new ArgumentException("At least one commit is required.", nameof(shas));
        foreach (var sha in shas)
        {
            if (string.IsNullOrEmpty(sha))
                throw new ArgumentException("A commit is null or empty.", nameof(shas));
        }
    }
}
