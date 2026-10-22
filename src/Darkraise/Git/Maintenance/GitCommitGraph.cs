using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Maintenance;

// Without a commit-graph file `git log --topo-order` must load every commit before it prints the first one, which is
// what the host's "write a commit-graph" offer is for.
public static class GitCommitGraph
{
    // True when git would use a commit-graph: core.commitGraph is not false, and a single file or a split chain is in
    // objects/info of the common dir or of an alternate object directory (git loads the first graph it finds across all
    // of them: commit-graph.c, prepare_commit_graph). An alternates file or entry that cannot be used is skipped.
    public static async Task<bool> ExistsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var setting = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["config", "--type=bool", "--get", "core.commitGraph"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        // Exit code 1: unset, and git's default is true.
        if (setting.ExitCode != 1)
        {
            if (!setting.Success)
                throw new GitCommandException(setting);
            if (setting.OutputText.Trim() == "false")
                return false;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return HasCommitGraph(Path.Combine(layout.CommonDir, "objects"), 0, seen);
    }

    // git reads the alternates files of the repository and of alternates nested up to five levels below it
    // (`link_alt_odb_entries` ignores a list at depth > 5), so the object directories it searches go six levels deep; an entry is an object directory, absolute or
    // relative to the objects directory that lists it, C-quoted when it starts with a double quote.
    private static bool HasCommitGraph(string objects, int depth, HashSet<string> seen)
    {
        if (!seen.Add(Path.GetFullPath(objects)))
            return false;
        var info = Path.Combine(objects, "info");
        if (
            File.Exists(Path.Combine(info, "commit-graph"))
            || File.Exists(Path.Combine(info, "commit-graphs", "commit-graph-chain"))
        )
            return true;

        var alternates = Path.Combine(info, "alternates");
        if (depth > 5 || !File.Exists(alternates))
            return false;
        string[] lines;
        try
        {
            lines = File.ReadAllLines(alternates);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        foreach (var line in lines)
        {
            var entry = line.TrimEnd('\r');
            if (entry.Length == 0 || entry[0] == '#')
                continue;
            var directory = GitQuotedPath.Read(Encoding.UTF8.GetBytes(entry));
            // A quoted \000 decodes to NUL, which no path may hold.
            if (directory.Contains('\0', StringComparison.Ordinal))
                continue;
            if (HasCommitGraph(Path.GetFullPath(directory, objects), depth + 1, seen))
                return true;
        }
        return false;
    }

    // Writes one commit-graph file with changed-path Bloom filters for every reachable commit, replacing a split
    // chain. An empty repository succeeds and writes nothing.
    public static async Task<GitOperationResult> WriteAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        // git prints progress into a pipe only when asked to.
        List<string> arguments = ["commit-graph", "write", "--reachable", "--changed-paths"];
        if (progress is not null)
            arguments.Add("--progress");
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, Progress = progress },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    // Sets fetch.writeCommitGraph=true in the repository's own config (the common config for a linked worktree), so
    // every fetch keeps the graph current.
    public static async Task<GitOperationResult> EnableWriteOnFetchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["config", "--local", "fetch.writeCommitGraph", "true"])
                {
                    IsRead = false,
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
