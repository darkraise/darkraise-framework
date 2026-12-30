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
    ) => RunAsync(runner, layout, AddArguments(path, branch, startPoint, newBranch), cancellationToken);

    // The command AddAsync runs; it throws for the same combinations.
    public static IReadOnlyList<string> AddArguments(string path, string? branch, string? startPoint, bool newBranch)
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
        return arguments;
    }

    // Without force git refuses a worktree with modified or untracked files. A locked worktree is refused even with
    // force (git wants "-f -f"): the host unlocks it first, so a lock keeps meaning "do not remove".
    public static Task<GitOperationResult> RemoveAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool force,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, RemoveArguments(path, force), cancellationToken);

    // The command RemoveAsync runs.
    public static IReadOnlyList<string> RemoveArguments(string path, bool force)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return force
            ? ["worktree", "remove", "--force", "--end-of-options", path]
            : ["worktree", "remove", "--end-of-options", path];
    }

    // An empty reason is the same as none.
    public static Task<GitOperationResult> LockAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string? reason,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, LockArguments(path, reason), cancellationToken);

    // The command LockAsync runs.
    public static IReadOnlyList<string> LockArguments(string path, string? reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return string.IsNullOrEmpty(reason)
            ? ["worktree", "lock", "--end-of-options", path]
            : ["worktree", "lock", "--reason", reason, "--end-of-options", path];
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
    ) => RunAsync(runner, layout, PruneArguments(), cancellationToken);

    // The command PruneAsync runs.
    public static IReadOnlyList<string> PruneArguments() => ["worktree", "prune"];

    // True when the worktree at path is detached and a commit its HEAD or its HEAD reflog names is reachable from no
    // ref and no other worktree's HEAD. Removing or pruning such a worktree deletes that reflog, the last thing that
    // names commits made there, so the host checks this first and offers to create a branch. False for a worktree on
    // a branch. Works for a worktree whose directory is gone; throws ArgumentException for a path that is no worktree
    // of the repository, and InvalidOperationException for a detached linked worktree whose administrative directory
    // cannot be found, since its reflog then cannot be checked. Pass WorktreeInfo.Path: git reports resolved paths (no
    // 8.3 short names or symlinks), and they are compared as is.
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

        var reflog =
            ReflogName(layout, target)
            ?? throw new InvalidOperationException($"The HEAD reflog of the worktree at '{path}' cannot be located.");
        var present = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, ["cat-file", "-e", head]), cancellationToken)
            .ConfigureAwait(false);
        if (!present.Success)
            throw new GitCommandException(present);

        var input = new StringBuilder().Append(head).Append('\n');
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
    // worktree's .git file (absolute, or relative to that directory). Null when no such directory exists. A directory
    // that cannot be read, or whose name could not be a ref component (the name goes into a revision), is skipped.
    private static string? ReflogName(RepositoryLayout layout, WorktreeInfo worktree)
    {
        if (worktree.IsMain)
            return "main-worktree/HEAD";
        var administrative = Path.Combine(layout.CommonDir, "worktrees");
        if (!Directory.Exists(administrative))
            return null;
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(administrative))
            {
                var name = Path.GetFileName(directory);
                if (!IsRefComponent(name))
                    continue;
                try
                {
                    var gitdir = File.ReadAllText(Path.Combine(directory, "gitdir")).TrimEnd('\r', '\n');
                    if (gitdir.Length == 0)
                        continue;
                    var worktreePath = Path.GetDirectoryName(Path.GetFullPath(gitdir, directory));
                    if (
                        worktreePath is not null
                        && string.Equals(Path.TrimEndingDirectorySeparator(worktreePath), worktree.Path, PathComparison)
                    )
                        return "worktrees/" + name + "/HEAD";
                }
                catch (Exception exception)
                    when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    continue;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return null;
    }

    private static bool IsRefComponent(string name) =>
        name.Length > 0
        && name[0] != '-'
        && name.IndexOfAny([' ', '~', '^', ':', '?', '*', '[', '\\']) < 0
        && !name.AsSpan().ContainsAnyInRange('\0', '\u001f')
        && !name.Contains('\u007f')
        && name != "@"
        && !name.Contains("@{", StringComparison.Ordinal)
        && !name.Contains("..", StringComparison.Ordinal)
        && !name.EndsWith('.')
        && !name.EndsWith(".lock", StringComparison.Ordinal);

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
