using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Submodules;

// Paths are relative to the work-tree root. The submodule commands take "--", not "--end-of-options".
// GitListing.SubmodulesAsync lists the submodules and their state.
public static class GitSubmodules
{
    // The user typed this URL, so a local path or file:// URL is allowed even though git's default
    // (protocol.file.allow=user) refuses the file transport inside submodule commands since 2.38.1.
    public static Task<GitOperationResult> AddAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string url,
        string path,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, AddArguments(url, path), progress, cancellationToken);

    // The command AddAsync runs, its "-c protocol.file.allow=always" included.
    public static IReadOnlyList<string> AddArguments(string url, string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        ArgumentException.ThrowIfNullOrEmpty(path);
        return ["-c", "protocol.file.allow=always", "submodule", "add", "--progress", "--", url, path];
    }

    // An empty list updates every submodule. The file transport keeps the user's own setting here: these URLs come
    // from a .gitmodules the repository brought in, which is what CVE-2022-39253 abused.
    public static Task<GitOperationResult> UpdateAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> paths,
        bool init,
        bool recursive,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, UpdateArguments(paths, init, recursive), progress, cancellationToken);

    // The command UpdateAsync runs.
    public static IReadOnlyList<string> UpdateArguments(IReadOnlyList<string> paths, bool init, bool recursive)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var arguments = new List<string> { "submodule", "update" };
        if (init)
            arguments.Add("--init");
        if (recursive)
            arguments.Add("--recursive");
        arguments.Add("--progress");
        arguments.AddRange(Pathspec(paths));
        return arguments;
    }

    // Empties the submodule's work tree and drops its URL from .git/config; its git dir under .git/modules stays.
    // Without force git refuses a submodule with local modifications. A path git would normalize to the work-tree root
    // (".", "a/..", an absolute path), which would deinit every submodule, throws ArgumentException.
    public static Task<GitOperationResult> DeinitAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool force,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, DeinitArguments(path, force), null, cancellationToken);

    // The command DeinitAsync runs; it throws for the same paths.
    public static IReadOnlyList<string> DeinitArguments(string path, bool force)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!PathspecArguments.IsPlainRelative(path))
            throw new ArgumentException($"'{path}' is not a path relative to the work-tree root.", nameof(path));
        string[] arguments = force ? ["submodule", "deinit", "--force"] : ["submodule", "deinit"];
        return [.. arguments, .. Pathspec([path])];
    }

    // Copies the URLs in .gitmodules into .git/config and the submodules' remotes, nested ones included.
    public static Task<GitOperationResult> SyncAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, ["submodule", "sync", "--recursive"], null, cancellationToken);

    // Rewrites the URL in .gitmodules and syncs it; path is a submodule path, not a pathspec. The .gitmodules
    // change is left for the user to commit.
    public static Task<GitOperationResult> SetUrlAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string url,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, SetUrlArguments(path, url), null, cancellationToken);

    // The command SetUrlAsync runs.
    public static IReadOnlyList<string> SetUrlArguments(string path, string url)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(url);
        return ["submodule", "set-url", "--", path, url];
    }

    // The submodule commands have no --pathspec-from-file; a repository's submodule list fits on a command line.
    private static List<string> Pathspec(IReadOnlyList<string> paths)
    {
        var arguments = new List<string> { "--" };
        foreach (var path in paths)
        {
            ArgumentException.ThrowIfNullOrEmpty(path);
            arguments.Add(":(literal)" + path);
        }
        return arguments;
    }

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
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
