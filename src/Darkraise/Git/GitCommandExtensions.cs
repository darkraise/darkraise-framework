namespace Darkraise.Git;

/// <summary>
/// Extension methods for GitCommand providing convenient access to common Git operations.
/// </summary>
public static class GitCommandExtensions
{
    /// <summary>
    /// Initializes a new Git repository.
    /// </summary>
    public static Task<GitResult> InitAsync(
        this GitCommand command,
        string? directory = null,
        bool bare = false,
        string? initialBranch = null,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Init(directory, bare, initialBranch), progress, cancellationToken);
    }

    /// <summary>
    /// Adds a remote repository.
    /// </summary>
    public static Task<GitResult> AddRemoteAsync(
        this GitCommand command,
        string url,
        string name = "origin",
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.RemoteAdd(url, name), progress, cancellationToken);
    }

    /// <summary>
    /// Removes a remote repository.
    /// </summary>
    public static Task<GitResult> RemoveRemoteAsync(
        this GitCommand command,
        string name,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.RemoteRemove(name), progress, cancellationToken);
    }

    /// <summary>
    /// Fetches from a remote.
    /// </summary>
    public static Task<GitResult> FetchAsync(
        this GitCommand command,
        string remote = "origin",
        bool prune = false,
        bool all = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Fetch(remote, prune, all), progress, cancellationToken);
    }

    /// <summary>
    /// Pulls from a remote.
    /// </summary>
    public static Task<GitResult> PullAsync(
        this GitCommand command,
        string remote = "origin",
        string? branch = null,
        bool rebase = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Pull(remote, branch, rebase), progress, cancellationToken);
    }

    /// <summary>
    /// Pushes to a remote.
    /// </summary>
    public static Task<GitResult> PushAsync(
        this GitCommand command,
        string remote = "origin",
        string? branch = null,
        bool setUpstream = false,
        bool force = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Push(remote, branch, setUpstream, force), progress, cancellationToken);
    }

    /// <summary>
    /// Checks out a branch or commit.
    /// </summary>
    public static Task<GitResult> CheckoutAsync(
        this GitCommand command,
        string branch,
        bool createBranch = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Checkout(branch, createBranch), progress, cancellationToken);
    }

    /// <summary>
    /// Checks out specific files from a branch.
    /// </summary>
    public static Task<GitResult> CheckoutFilesAsync(
        this GitCommand command,
        string branch,
        IEnumerable<string> files,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Checkout(branch, files: files), progress, cancellationToken);
    }

    /// <summary>
    /// Creates a new branch.
    /// </summary>
    public static Task<GitResult> CreateBranchAsync(
        this GitCommand command,
        string name,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Branch(name), progress, cancellationToken);
    }

    /// <summary>
    /// Deletes a branch.
    /// </summary>
    public static Task<GitResult> DeleteBranchAsync(
        this GitCommand command,
        string name,
        bool force = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Branch(name, delete: !force, forceDelete: force), progress, cancellationToken);
    }

    /// <summary>
    /// Stages files for commit.
    /// </summary>
    public static Task<GitResult> AddAsync(
        this GitCommand command,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default,
        params string[] files
    )
    {
        return command.ExecuteAsync(GitArguments.Add(files), progress, cancellationToken);
    }

    /// <summary>
    /// Stages all changes.
    /// </summary>
    public static Task<GitResult> AddAllAsync(
        this GitCommand command,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Add(), progress, cancellationToken);
    }

    /// <summary>
    /// Commits staged changes.
    /// </summary>
    public static Task<GitResult> CommitAsync(
        this GitCommand command,
        string message,
        bool amend = false,
        bool allowEmpty = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Commit(message, amend, allowEmpty), progress, cancellationToken);
    }

    /// <summary>
    /// Gets the repository status.
    /// </summary>
    public static Task<GitResult> StatusAsync(
        this GitCommand command,
        bool porcelain = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Status(porcelain), progress, cancellationToken);
    }

    /// <summary>
    /// Gets the commit log.
    /// </summary>
    public static Task<GitResult> LogAsync(
        this GitCommand command,
        int? count = null,
        bool oneline = true,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Log(count, oneline: oneline), progress, cancellationToken);
    }

    /// <summary>
    /// Shows differences.
    /// </summary>
    public static Task<GitResult> DiffAsync(
        this GitCommand command,
        bool staged = false,
        bool stat = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Diff(staged, stat), progress, cancellationToken);
    }

    /// <summary>
    /// Stashes changes.
    /// </summary>
    public static Task<GitResult> StashAsync(
        this GitCommand command,
        string? message = null,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Stash(message), progress, cancellationToken);
    }

    /// <summary>
    /// Pops stashed changes.
    /// </summary>
    public static Task<GitResult> StashPopAsync(
        this GitCommand command,
        int? index = null,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.StashPop(index), progress, cancellationToken);
    }

    /// <summary>
    /// Lists files in a tree.
    /// </summary>
    public static Task<GitResult> LsTreeAsync(
        this GitCommand command,
        string treeish = "HEAD",
        bool recursive = true,
        bool nameOnly = true,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.LsTree(treeish, recursive, nameOnly), progress, cancellationToken);
    }

    /// <summary>
    /// Resets the repository.
    /// </summary>
    public static Task<GitResult> ResetAsync(
        this GitCommand command,
        string mode = "mixed",
        string target = "HEAD",
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Reset(mode, target), progress, cancellationToken);
    }

    /// <summary>
    /// Merges a branch.
    /// </summary>
    public static Task<GitResult> MergeAsync(
        this GitCommand command,
        string branch,
        bool noFf = false,
        bool squash = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Merge(branch, noFf, squash), progress, cancellationToken);
    }

    /// <summary>
    /// Rebases onto a branch.
    /// </summary>
    public static Task<GitResult> RebaseAsync(
        this GitCommand command,
        string upstream,
        string? onto = null,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Rebase(upstream, onto), progress, cancellationToken);
    }

    /// <summary>
    /// Creates a tag.
    /// </summary>
    public static Task<GitResult> TagAsync(
        this GitCommand command,
        string name,
        string? message = null,
        string? commit = null,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Tag(name, message, commit), progress, cancellationToken);
    }

    /// <summary>
    /// Gets a configuration value.
    /// </summary>
    public static Task<GitResult> ConfigGetAsync(
        this GitCommand command,
        string key,
        bool global = false,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Config(key, global: global), cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Sets a configuration value.
    /// </summary>
    public static Task<GitResult> ConfigSetAsync(
        this GitCommand command,
        string key,
        string value,
        bool global = false,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.Config(key, value, global), progress, cancellationToken);
    }

    /// <summary>
    /// Adds a value to a multi-valued configuration key.
    /// </summary>
    public static Task<GitResult> ConfigAddAsync(
        this GitCommand command,
        string key,
        string value,
        bool global = false,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.ConfigAdd(key, value, global), cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Gets all values for a multi-valued configuration key.
    /// </summary>
    public static Task<GitResult> ConfigGetAllAsync(
        this GitCommand command,
        string key,
        bool global = false,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.ConfigGetAll(key, global), cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Unsets a configuration value.
    /// </summary>
    public static Task<GitResult> ConfigUnsetAsync(
        this GitCommand command,
        string key,
        string? valueRegex = null,
        bool global = false,
        CancellationToken cancellationToken = default
    )
    {
        return command.ExecuteAsync(GitArguments.ConfigUnset(key, valueRegex, global), cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Adds a path to the global safe.directory configuration.
    /// </summary>
    public static Task<GitResult> AddSafeDirectoryAsync(
        this GitCommand command,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        var key = $"{GitConsts.Section.Safe}.{GitConsts.Property.Directory}";
        return command.ConfigAddAsync(key, path, global: true, cancellationToken);
    }

    /// <summary>
    /// Gets all paths in the global safe.directory configuration.
    /// </summary>
    public static async Task<IReadOnlyList<string>> GetSafeDirectoriesAsync(
        this GitCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var key = $"{GitConsts.Section.Safe}.{GitConsts.Property.Directory}";
        var result = await command.ConfigGetAllAsync(key, global: true, cancellationToken).ConfigureAwait(false);

        return result.Success ? result.Output : [];
    }

    /// <summary>
    /// Checks if a path is in the global safe.directory configuration.
    /// </summary>
    public static async Task<bool> IsSafeDirectoryAsync(
        this GitCommand command,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        var directories = await command.GetSafeDirectoriesAsync(cancellationToken).ConfigureAwait(false);

        var normalized = path.Replace('\\', '/');
        return directories.Any(d =>
            string.Equals(d.Replace('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase) || d == "*"
        );
    }

    /// <summary>
    /// Removes a path from the global safe.directory configuration.
    /// </summary>
    public static Task<GitResult> RemoveSafeDirectoryAsync(
        this GitCommand command,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        var key = $"{GitConsts.Section.Safe}.{GitConsts.Property.Directory}";
        // Use exact path as value regex to unset only the matching entry
        var escapedPath = System.Text.RegularExpressions.Regex.Escape(path);
        return command.ConfigUnsetAsync(key, $"^{escapedPath}$", global: true, cancellationToken);
    }

    /// <summary>
    /// Gets the current commit hash.
    /// </summary>
    public static async Task<string?> GetCurrentCommitAsync(
        this GitCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var result = await command
            .ExecuteAsync(GitArguments.RevParse("HEAD"), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.Success && result.Output.Count > 0 ? result.Output[0] : null;
    }

    /// <summary>
    /// Gets the current branch name.
    /// </summary>
    public static async Task<string?> GetCurrentBranchAsync(
        this GitCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var result = await command
            .ExecuteAsync("rev-parse --abbrev-ref HEAD", cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.Success && result.Output.Count > 0 ? result.Output[0] : null;
    }

    /// <summary>
    /// Gets the list of remotes.
    /// </summary>
    public static async Task<IReadOnlyList<string>> GetRemotesAsync(
        this GitCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var result = await command.ExecuteAsync("remote", cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success ? result.Output : [];
    }

    /// <summary>
    /// Gets the list of branches.
    /// </summary>
    public static async Task<IReadOnlyList<string>> GetBranchesAsync(
        this GitCommand command,
        bool all = false,
        CancellationToken cancellationToken = default
    )
    {
        var result = await command
            .ExecuteAsync(GitArguments.Branch(listAll: all), cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success)
            return [];

        return result.Output.Select(b => b.TrimStart('*', ' ').Trim()).Where(b => !string.IsNullOrWhiteSpace(b)).ToList();
    }

    /// <summary>
    /// Gets the list of tags.
    /// </summary>
    public static async Task<IReadOnlyList<string>> GetTagsAsync(
        this GitCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var result = await command.ExecuteAsync("tag", cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success ? result.Output : [];
    }
}
