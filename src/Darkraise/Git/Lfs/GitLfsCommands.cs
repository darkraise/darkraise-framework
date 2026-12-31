using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Lfs;

// Every command but StatusAsync needs the git-lfs binary; without it git fails with "'lfs' is not a git command".
public static partial class GitLfs
{
    public static async Task<LfsStatus> StatusAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var version = await ReadAsync(runner, layout, ["lfs", "version"], cancellationToken).ConfigureAwait(false);
        var installed = version.Success && IsLfsVersion(version.OutputText);

        // Exit code 1: no lfs filter in any config layer.
        var filter = await ReadAsync(
                runner,
                layout,
                ["config", "--get-regexp", @"^filter\.lfs\.(process|clean)$"],
                cancellationToken
            )
            .ConfigureAwait(false);
        if (filter.ExitCode is not (0 or 1))
            throw new GitCommandException(filter);

        // --git-path honours core.hooksPath; a relative answer is relative to the directory git ran in.
        var hookPath = await ReadAsync(runner, layout, ["rev-parse", "--git-path", "hooks/pre-push"], cancellationToken)
            .ConfigureAwait(false);
        if (!hookPath.Success)
            throw new GitCommandException(hookPath);
        var hook = Path.GetFullPath(hookPath.OutputText.Trim(), layout.CommandDirectory);
        var hooked = File.Exists(hook) && IsLfsHook(await File.ReadAllTextAsync(hook, cancellationToken).ConfigureAwait(false));

        IReadOnlyList<string> patterns = [];
        if (layout.WorkTree is { } workTree && File.Exists(Path.Combine(workTree, ".gitattributes")))
        {
            var text = await File.ReadAllTextAsync(Path.Combine(workTree, ".gitattributes"), cancellationToken)
                .ConfigureAwait(false);
            patterns = ParseTrackedPatterns(text);
        }

        return new LfsStatus(installed, filter.Success && hooked, patterns);
    }

    // "git lfs install --local": the lfs filter in the repository's own config plus its hooks.
    public static Task<GitOperationResult> InstallAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, InstallArguments(), cancellationToken);

    // The command InstallAsync runs.
    public static IReadOnlyList<string> InstallArguments() => ["lfs", "install", "--local"];

    // Adds "<pattern> filter=lfs diff=lfs merge=lfs -text" to the root .gitattributes (git lfs writes a space as
    // [[:space:]]) and installs the repository's hooks; tracking a pattern twice changes nothing.
    public static Task<GitOperationResult> TrackAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string pattern,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, TrackArguments(pattern), cancellationToken);

    // The command TrackAsync runs.
    public static IReadOnlyList<string> TrackArguments(string pattern)
    {
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        return ["lfs", "track", "--", pattern];
    }

    // Removes the pattern's line; an unknown pattern succeeds and changes nothing.
    public static Task<GitOperationResult> UntrackAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string pattern,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, UntrackArguments(pattern), cancellationToken);

    // The command UntrackAsync runs.
    public static IReadOnlyList<string> UntrackArguments(string pattern)
    {
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        return ["lfs", "untrack", "--", pattern];
    }

    // Downloads the LFS objects of the current branch into .git/lfs without touching the work tree. git-lfs prints no
    // progress into a Windows pipe, even with lfs.forceprogress, so there is none to report.
    public static Task<GitOperationResult> FetchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, ["lfs", "fetch"], cancellationToken);

    // Fetches, then replaces the pointer files in the work tree with their content.
    public static Task<GitOperationResult> PullAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, ["lfs", "pull"], cancellationToken);

    private static Task<GitRunResult> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    ) => runner.RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken);

    private static async Task<GitOperationResult> WriteAsync(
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
