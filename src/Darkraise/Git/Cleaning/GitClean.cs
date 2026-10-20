using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;

namespace Darkraise.Git.Cleaning;

// The host previews, lets the user pick entries, copies the picked entries into its backup folder (a directory
// entry is removed whole, so it copies the whole directory), then cleans exactly those entries. Nested repositories
// are never listed or removed.
public static class GitClean
{
    // Paths relative to the work-tree root as "git clean -n" prints them; a directory ends with '/'. Without
    // ignored, a directory holding ignored files is not listed: its untracked files are listed one by one instead.
    public static async Task<IReadOnlyList<string>> PreviewAsync(
        GitRunner runner,
        RepositoryLayout layout,
        bool directories,
        bool ignored,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var arguments = new List<string> { "clean", "-n" };
        if (directories)
            arguments.Add("-d");
        if (ignored)
            arguments.Add("-x");
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!run.Success)
            throw new GitCommandException(run);
        return ParsePreview(run.OutputText);
    }

    // Removes exactly the given preview entries. -d -x let a named directory or ignored file go; because every path
    // is a literal pathspec, and a path git would normalize to the work-tree root (".", "a/..", an absolute path)
    // throws ArgumentException before git runs, nothing outside the named entries is touched, and a tracked path is
    // left alone. A directory entry goes whole, including anything created in it after the preview, so the host backs
    // it up immediately before this call, inside the same write-queue operation.
    public static async Task<GitOperationResult> CleanAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
            throw new ArgumentException("At least one path is required.", nameof(paths));
        foreach (var path in paths)
        {
            ArgumentException.ThrowIfNullOrEmpty(path);
            if (!PathspecArguments.IsPlainRelative(path))
                throw new ArgumentException($"'{path}' is not a path relative to the work-tree root.", nameof(paths));
        }

        // git clean has no --pathspec-from-file, so a long list goes in several runs.
        GitOperationResult? last = null;
        foreach (var pathspec in GitStaging.InlinePathspecs([.. paths]))
        {
            var run = await runner
                .RunAsync(
                    new GitInvocation(layout.CommandDirectory, ["clean", "-f", "-d", "-x", "-q", .. pathspec]) { IsRead = false },
                    cancellationToken
                )
                .ConfigureAwait(false);
            last = GitOperationResult.From(run);
            if (!last.Success)
                return last;
        }
        return last!;
    }

    // Lines are "Would remove <path>", the path C-quoted when it holds '"', '\' or a control character; other lines
    // ("Would skip repository <path>") are not removals.
    internal static IReadOnlyList<string> ParsePreview(string output)
    {
        const string prefix = "Would remove ";
        var paths = new List<string>();
        foreach (var line in output.Split('\n'))
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal))
                paths.Add(GitQuotedPath.Read(Encoding.UTF8.GetBytes(line[prefix.Length..])));
        }
        return paths;
    }
}
