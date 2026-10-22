using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;

namespace Darkraise.Git.Worktrees;

// A relative path resolves against layout.CommandDirectory, where git runs. GitListing.WorktreesAsync lists the
// worktrees.
public static class GitWorktrees
{
    // branch null: a detached worktree at startPoint (HEAD when null). newBranch: creates branch at startPoint (HEAD
    // when null). Otherwise checks out the existing branch, so startPoint must be null; git refuses a branch that is
    // checked out in another worktree.
    public static Task<GitOperationResult> AddAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string? branch,
        string? startPoint,
        bool newBranch,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (branch is not null)
            ArgumentException.ThrowIfNullOrEmpty(branch);
        if (branch is null && newBranch)
            throw new ArgumentException("A new branch needs a name.", nameof(branch));
        if (branch is not null && !newBranch && startPoint is not null)
            throw new ArgumentException("An existing branch is checked out at its own tip.", nameof(startPoint));

        var arguments = new List<string> { "worktree", "add" };
        if (branch is null)
            arguments.Add("--detach");
        else if (newBranch)
            arguments.AddRange(["-b", branch]);
        arguments.AddRange(["--end-of-options", path]);
        if (branch is not null && !newBranch)
            arguments.Add(branch);
        else if (startPoint is not null)
            arguments.Add(startPoint);
        return RunAsync(runner, layout, arguments, cancellationToken);
    }

    // Without force git refuses a worktree with modified or untracked files. A locked worktree is refused even with
    // force (git wants "-f -f"): the host unlocks it first, so a lock keeps meaning "do not remove".
    public static Task<GitOperationResult> RemoveAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool force,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string[] arguments = force
            ? ["worktree", "remove", "--force", "--end-of-options", path]
            : ["worktree", "remove", "--end-of-options", path];
        return RunAsync(runner, layout, arguments, cancellationToken);
    }

    // An empty reason is the same as none.
    public static Task<GitOperationResult> LockAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string? reason,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string[] arguments = string.IsNullOrEmpty(reason)
            ? ["worktree", "lock", "--end-of-options", path]
            : ["worktree", "lock", "--reason", reason, "--end-of-options", path];
        return RunAsync(runner, layout, arguments, cancellationToken);
    }

    public static Task<GitOperationResult> UnlockAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return RunAsync(runner, layout, ["worktree", "unlock", "--end-of-options", path], cancellationToken);
    }

    // Drops the administrative files of worktrees whose directory is gone, whatever their age; locked ones stay.
    public static Task<GitOperationResult> PruneAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, ["worktree", "prune"], cancellationToken);

    // True when the worktree at path is detached and a commit its HEAD or its HEAD reflog names is reachable from no
    // ref and no other worktree's HEAD. Removing or pruning such a worktree deletes that reflog, the last thing that
    // names commits made there, so the host checks this first and offers to create a branch. False for a worktree on
    // a branch. Works for a worktree whose directory is gone; throws ArgumentException for a path that is no worktree
    // of the repository. Pass WorktreeInfo.Path: git reports resolved paths (no 8.3 short names or symlinks), and they
    // are compared as is.
    public static async Task<bool> HasUnreachableHeadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, layout.CommandDirectory));
        var worktrees = await GitListing.WorktreesAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        var target =
            worktrees.FirstOrDefault(worktree => string.Equals(worktree.Path, full, PathComparison))
            ?? throw new ArgumentException($"'{path}' is not a worktree of this repository.", nameof(path));
        if (target.Branch is not null || target.Head is not { } head)
            return false;

        var input = new StringBuilder().Append(head).Append('\n');
        if (ReflogName(layout, target) is { } reflog)
        {
            var log = await runner
                .RunAsync(
                    new GitInvocation(
                        layout.CommandDirectory,
                        ["log", "-g", "--no-show-signature", "--format=%H", "--end-of-options", reflog]
                    ),
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (!log.Success)
                throw new GitCommandException(log);
            input.Append(log.OutputText);
        }

        // Prints a commit the candidates reach that no ref and no other worktree's HEAD reaches; --ignore-missing
        // skips reflog entries whose commit gc already removed.
        input.Append("--not\n--glob=refs/*\n");
        foreach (var other in worktrees)
        {
            if (!ReferenceEquals(other, target) && other.Head is { } otherHead)
                input.Append(otherHead).Append('\n');
        }
        var unreachable = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-list", "--max-count=1", "--ignore-missing", "--stdin"])
                {
                    StandardInput = Encoding.UTF8.GetBytes(input.ToString()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!unreachable.Success)
            throw new GitCommandException(unreachable);
        return unreachable.OutputText.Trim().Length > 0;
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // The name the worktree's HEAD reflog goes by from any worktree: main-worktree/HEAD for the main one, and
    // worktrees/<id>/HEAD for a linked one, where <id> is the administrative directory whose gitdir file names the
    // worktree's .git file (absolute, or relative to that directory). Null when no such directory exists.
    private static string? ReflogName(RepositoryLayout layout, WorktreeInfo worktree)
    {
        if (worktree.IsMain)
            return "main-worktree/HEAD";
        var administrative = Path.Combine(layout.CommonDir, "worktrees");
        if (!Directory.Exists(administrative))
            return null;
        foreach (var directory in Directory.EnumerateDirectories(administrative))
        {
            string gitdir;
            try
            {
                gitdir = File.ReadAllText(Path.Combine(directory, "gitdir")).TrimEnd('\r', '\n');
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (gitdir.Length == 0)
                continue;
            var worktreePath = Path.GetDirectoryName(Path.GetFullPath(gitdir, directory));
            if (
                worktreePath is not null
                && string.Equals(Path.TrimEndingDirectorySeparator(worktreePath), worktree.Path, PathComparison)
            )
                return "worktrees/" + Path.GetFileName(directory) + "/HEAD";
        }
        return null;
    }

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false }, cancellationToken)
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
