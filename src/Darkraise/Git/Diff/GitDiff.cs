using System.Globalization;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

// Commit and range diffs use the diff-tree plumbing command, which ignores the user's diff.* settings
// (noprefix, external drivers, textconv, submodule=log) that would change the patch format.
public static class GitDiff
{
    public static async Task<FileDiff?> ReadCommitFileAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        string path,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        // Rename detection needs both sides inside the pathspec, so find the change (and its old path) first.
        var changes = await RunAsync(
                runner,
                layout,
                ["diff-tree", "-r", "-z", "--name-status", "-M", .. CommitRange(commit)],
                cancellationToken
            )
            .ConfigureAwait(false);
        FileChange? change = null;
        foreach (var candidate in NameStatusParser.Parse(changes))
        {
            if (candidate.Path == path)
            {
                change = candidate;
                break;
            }
        }
        if (change is null)
            return null;

        string[] pathspec = change.OldPath is { } oldPath ? [oldPath, change.Path] : [change.Path];
        var patch = await RunAsync(
                runner,
                layout,
                [.. PatchArguments(options), .. CommitRange(commit), .. Literal(pathspec)],
                cancellationToken
            )
            .ConfigureAwait(false);
        foreach (var diff in UnifiedDiffParser.Parse(patch, options))
        {
            if ((diff.NewPath ?? diff.OldPath) == change.Path)
                return diff;
        }

        // With IgnoreWhitespace, diff-tree prints nothing at all for a whitespace-only change.
        return new FileDiff(
            change.Kind == ChangeKind.Added ? null : change.OldPath ?? change.Path,
            change.Kind == ChangeKind.Deleted ? null : change.Path,
            change.Kind,
            false,
            null,
            null,
            change.Similarity,
            [],
            false
        );
    }

    public static async Task<IReadOnlyList<FileDiff>> ReadCommitAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(options);

        var patch = await RunAsync(runner, layout, [.. PatchArguments(options), .. CommitRange(commit)], cancellationToken)
            .ConfigureAwait(false);
        return UnifiedDiffParser.Parse(patch, options);
    }

    public static async Task<IReadOnlyList<FileDiff>> ReadRangeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string fromRevision,
        string toRevision,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(fromRevision);
        ArgumentNullException.ThrowIfNull(toRevision);
        ArgumentNullException.ThrowIfNull(options);

        var patch = await RunAsync(
                runner,
                layout,
                [.. PatchArguments(options), "--end-of-options", fromRevision, toRevision, "--"],
                cancellationToken
            )
            .ConfigureAwait(false);
        return UnifiedDiffParser.Parse(patch, options);
    }

    internal static string[] PatchArguments(DiffOptions options)
    {
        var context = "-U" + Math.Max(0, options.ContextLines).ToString(CultureInfo.InvariantCulture);
        return options.IgnoreWhitespace
            ? ["diff-tree", "-r", "-p", "-M", "--no-color", context, "-w"]
            : ["diff-tree", "-r", "-p", "-M", "--no-color", context];
    }

    // Changes are against the first parent, and a root commit against the empty tree, as in GitCommitDetails.
    private static string[] CommitRange(CommitInfo commit) =>
        commit.Parents.Count == 0 ? ["--root", "--no-commit-id", commit.Sha] : [commit.Parents[0], commit.Sha];

    private static IEnumerable<string> Literal(IEnumerable<string> paths)
    {
        yield return "--";
        foreach (var path in paths)
            yield return ":(literal)" + path;
    }

    private static async Task<byte[]> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return result.StandardOutput;
    }
}
