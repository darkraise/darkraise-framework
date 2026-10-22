using System.Text.RegularExpressions;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Branching;

public static partial class GitBranching
{
    // A new branch never tracks its start point here, whatever branch.autoSetupMerge says: branching off
    // origin/main for a feature must not make origin/main the feature's upstream. SetUpstreamAsync sets one.
    public static Task<GitOperationResult> CreateBranchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string name,
        string startPoint,
        bool checkout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(startPoint);

        string[] arguments = checkout
            ? ["switch", "--no-guess", "-c", name, "--no-track", "--end-of-options", startPoint]
            : ["branch", "--no-track", "--end-of-options", name, startPoint];
        return WriteAsync(runner, layout, arguments, cancellationToken);
    }

    public static Task<GitOperationResult> RenameBranchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string oldName,
        string newName,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(oldName);
        ArgumentException.ThrowIfNullOrEmpty(newName);
        return WriteAsync(runner, layout, ["branch", "-m", "--end-of-options", oldName, newName], cancellationToken);
    }

    // DeletedTip is the commit the branch pointed at, from git's own "Deleted branch <name> (was <sha>)." line, so the
    // host can offer to restore it; null when git refused. core.abbrev=no makes git print the full id.
    public static async Task<(GitOperationResult Result, string? DeletedTip)> DeleteBranchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string name,
        bool force,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        var result = await WriteAsync(
                runner,
                layout,
                ["-c", "core.abbrev=no", "branch", force ? "-D" : "-d", "--end-of-options", name],
                cancellationToken
            )
            .ConfigureAwait(false);
        return (result, result.Success ? DeletedTip(result.Run.OutputText) : null);
    }

    internal static string? DeletedTip(string output)
    {
        var match = DeletedLine().Match(output);
        return match.Success ? match.Groups["sha"].Value : null;
    }

    [GeneratedRegex(@"^Deleted branch \S+ \(was (?<sha>[0-9a-f]{40}|[0-9a-f]{64})\)\.\r?$", RegexOptions.Multiline)]
    private static partial Regex DeletedLine();

    // Deletes refs/heads/<branch> on the remote; git also drops the matching remote-tracking ref.
    public static Task<GitOperationResult> DeleteRemoteBranchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string remote,
        string branch,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(remote);
        ArgumentException.ThrowIfNullOrEmpty(branch);
        return WriteAsync(runner, layout, ["push", "--end-of-options", remote, ":refs/heads/" + branch], cancellationToken);
    }

    // upstream is a remote-tracking or local branch ("origin/main"); null removes the branch's upstream.
    public static Task<GitOperationResult> SetUpstreamAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string branch,
        string? upstream,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(branch);
        if (upstream is not null)
            ArgumentException.ThrowIfNullOrEmpty(upstream);

        string[] arguments = upstream is null
            ? ["branch", "--unset-upstream", "--end-of-options", branch]
            : ["branch", "--set-upstream-to=" + upstream, "--end-of-options", branch];
        return WriteAsync(runner, layout, arguments, cancellationToken);
    }
}
