using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Remotes;

public enum PullMode
{
    FastForwardOnly,
    Rebase,
    Merge,
}

public sealed record FetchRequest
{
    // Null fetches git's default remote; All fetches every remote and ignores Remote.
    public string? Remote { get; init; }

    public bool All { get; init; }

    public bool Prune { get; init; }

    public bool Tags { get; init; }
}

public sealed record PullRequest(string Remote, string Branch)
{
    public PullMode Mode { get; init; } = PullMode.FastForwardOnly;

    public bool AutoStash { get; init; }
}

public sealed record PushRequest(string Remote, string LocalBranch)
{
    // Null pushes to the branch of the same name.
    public string? RemoteBranch { get; init; }

    public bool SetUpstream { get; init; }

    public bool ForceWithLease { get; init; }

    public bool Tags { get; init; }
}

// Each run passes --progress, so git reports progress even though stderr is a pipe. Every mode and switch is
// spelled out (--no-rebase, --no-autostash, --ff), so pull.rebase, pull.ff and rebase.autoStash cannot change
// what the request asked for. --end-of-options keeps a remote or branch name from being read as an option.
public static class GitRemoteOperations
{
    public static Task<GitOperationResult> FetchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        FetchRequest request,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var arguments = new List<string> { "fetch", "--progress" };
        // --no-prune-tags: a user's fetch.pruneTags would otherwise delete tags that exist only locally.
        if (request.Prune)
            arguments.AddRange(["--prune", "--no-prune-tags"]);
        if (request.Tags)
            arguments.Add("--tags");
        if (request.All)
            arguments.Add("--all");
        else if (request.Remote is { } remote)
            arguments.AddRange(["--end-of-options", remote]);
        return RunAsync(runner, layout, arguments, progress, cancellationToken);
    }

    public static Task<GitOperationResult> PullAsync(
        GitRunner runner,
        RepositoryLayout layout,
        PullRequest request,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Remote);
        ArgumentNullException.ThrowIfNull(request.Branch);

        var arguments = new List<string> { "pull", "--progress" };
        arguments.AddRange(
            request.Mode switch
            {
                PullMode.FastForwardOnly => ["--no-rebase", "--ff-only"],
                PullMode.Rebase => ["--rebase"],
                PullMode.Merge => ["--no-rebase", "--ff", "--no-edit"],
                _ => throw new ArgumentOutOfRangeException(nameof(request), request.Mode, "Unknown pull mode."),
            }
        );
        arguments.Add(request.AutoStash ? "--autostash" : "--no-autostash");
        arguments.AddRange(["--end-of-options", request.Remote, request.Branch]);
        return RunAsync(runner, layout, arguments, progress, cancellationToken);
    }

    // Full ref names on both sides, so a tag that shares the branch's name cannot be pushed instead.
    public static Task<GitOperationResult> PushAsync(
        GitRunner runner,
        RepositoryLayout layout,
        PushRequest request,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Remote);
        ArgumentNullException.ThrowIfNull(request.LocalBranch);
        RequireShortBranchName(request.LocalBranch, nameof(request));
        if (request.RemoteBranch is { } remoteBranch)
            RequireShortBranchName(remoteBranch, nameof(request));

        var arguments = new List<string> { "push", "--progress" };
        if (request.SetUpstream)
            arguments.Add("--set-upstream");
        // A lease alone checks the remote-tracking ref, which a background fetch keeps current; --force-if-includes
        // also requires that ref's tip to have been integrated locally, so fetched-but-unseen work is not overwritten.
        if (request.ForceWithLease)
            arguments.AddRange(["--force-with-lease", "--force-if-includes"]);
        if (request.Tags)
            arguments.Add("--tags");
        arguments.AddRange([
            "--end-of-options",
            request.Remote,
            $"refs/heads/{request.LocalBranch}:refs/heads/{request.RemoteBranch ?? request.LocalBranch}",
        ]);
        return RunAsync(runner, layout, arguments, progress, cancellationToken);
    }

    // PushAsync prepends refs/heads/ itself, so a full ref name or a refspec would name a different ref.
    private static void RequireShortBranchName(string branch, string parameterName)
    {
        if (branch.StartsWith("refs/", StringComparison.Ordinal) || branch.Contains(':', StringComparison.Ordinal))
            throw new ArgumentException($"'{branch}' is not a short branch name.", parameterName);
    }

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        List<string> arguments,
        IProgress<GitProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, Progress = progress },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
