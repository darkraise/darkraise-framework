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
    ) => WriteAsync(runner, layout, CreateBranchArguments(name, startPoint, checkout), cancellationToken);

    // The command CreateBranchAsync runs.
    public static IReadOnlyList<string> CreateBranchArguments(string name, string startPoint, bool checkout)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(startPoint);
        return checkout
            ? ["switch", "--no-guess", "-c", name, "--no-track", "--end-of-options", startPoint]
            : ["branch", "--no-track", "--end-of-options", name, startPoint];
    }

    public static Task<GitOperationResult> RenameBranchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string oldName,
        string newName,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, RenameBranchArguments(oldName, newName), cancellationToken);

    // The command RenameBranchAsync runs.
    public static IReadOnlyList<string> RenameBranchArguments(string oldName, string newName)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldName);
        ArgumentException.ThrowIfNullOrEmpty(newName);
        return ["branch", "-m", "--end-of-options", oldName, newName];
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
        var result = await WriteAsync(runner, layout, DeleteBranchArguments(name, force), cancellationToken)
            .ConfigureAwait(false);
        return (result, result.Success ? DeletedTip(result.Run.OutputText) : null);
    }

    // The command DeleteBranchAsync runs, its "-c core.abbrev=no" included.
    public static IReadOnlyList<string> DeleteBranchArguments(string name, bool force)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return ["-c", "core.abbrev=no", "branch", force ? "-D" : "-d", "--end-of-options", name];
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
    ) => WriteAsync(runner, layout, DeleteRemoteBranchArguments(remote, branch), cancellationToken);

    // The command DeleteRemoteBranchAsync runs.
    public static IReadOnlyList<string> DeleteRemoteBranchArguments(string remote, string branch)
    {
        ArgumentException.ThrowIfNullOrEmpty(remote);
        ArgumentException.ThrowIfNullOrEmpty(branch);
        return ["push", "--end-of-options", remote, ":refs/heads/" + branch];
    }

    // upstream is a remote-tracking or local branch ("origin/main"); null removes the branch's upstream.
    public static Task<GitOperationResult> SetUpstreamAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string branch,
        string? upstream,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, SetUpstreamArguments(branch, upstream), cancellationToken);

    // The command SetUpstreamAsync runs.
    public static IReadOnlyList<string> SetUpstreamArguments(string branch, string? upstream)
    {
        ArgumentException.ThrowIfNullOrEmpty(branch);
        if (upstream is not null)
            ArgumentException.ThrowIfNullOrEmpty(upstream);

        return upstream is null
            ? ["branch", "--unset-upstream", "--end-of-options", branch]
            : ["branch", "--set-upstream-to=" + upstream, "--end-of-options", branch];
    }
}
