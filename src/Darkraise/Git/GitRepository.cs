namespace Darkraise.Git;

/// <summary>
/// Represents a local Git repository.
/// </summary>
public class GitRepository : IDisposable
{
    private readonly GitCommand _command;
    private GitConfigFile? _configFile;
    private bool _disposed;

    /// <summary>
    /// Creates a new GitRepository instance for the specified path.
    /// </summary>
    /// <param name="repositoryPath">The path to the repository root.</param>
    public GitRepository(string repositoryPath)
    {
        if (string.IsNullOrEmpty(repositoryPath))
            throw new ArgumentNullException(nameof(repositoryPath));

        if (!GitHelper.IsGitRepository(repositoryPath))
            throw new ArgumentException($"The specified path is not a Git repository: {repositoryPath}", nameof(repositoryPath));

        Path = repositoryPath;
        Name = System.IO.Path.GetFileName(repositoryPath);
        GitDirectory = GetGitDirectory(repositoryPath);
        _command = new GitCommand(repositoryPath, Name);
    }

    /// <summary>
    /// Gets the repository path.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Gets the repository name (directory name).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the .git directory path.
    /// </summary>
    public string GitDirectory { get; }

    /// <summary>
    /// Gets the Git command executor for this repository.
    /// </summary>
    public GitCommand Command => _command;

    /// <summary>
    /// Gets the repository configuration.
    /// </summary>
    public GitConfigFile Config
    {
        get
        {
            _configFile ??= new GitConfigFile(System.IO.Path.Combine(GitDirectory, GitConsts.Files.Config));
            return _configFile;
        }
    }

    /// <summary>
    /// Gets the current branch name.
    /// </summary>
    public string? CurrentBranch => GetCurrentBranch();

    /// <summary>
    /// Gets the current HEAD reference.
    /// </summary>
    public string? Head => GetHead();

    /// <summary>
    /// Opens an existing Git repository at the specified path.
    /// </summary>
    /// <param name="path">The path to the repository.</param>
    /// <returns>A GitRepository instance.</returns>
    public static GitRepository Open(string path)
    {
        var root = GitHelper.FindRepositoryRoot(path);
        if (root == null)
            throw new ArgumentException($"No Git repository found at or above: {path}", nameof(path));

        return new GitRepository(root);
    }

    /// <summary>
    /// Tries to open a Git repository at the specified path.
    /// </summary>
    /// <param name="path">The path to the repository.</param>
    /// <param name="repository">The opened repository, or null if not found.</param>
    /// <returns>True if the repository was opened successfully.</returns>
    public static bool TryOpen(string path, out GitRepository? repository)
    {
        try
        {
            var root = GitHelper.FindRepositoryRoot(path);
            if (root != null)
            {
                repository = new GitRepository(root);
                return true;
            }
        }
        catch
        {
            // Ignore errors
        }

        repository = null;
        return false;
    }

    /// <summary>
    /// Gets the current branch name by reading the HEAD file.
    /// </summary>
    private string? GetCurrentBranch()
    {
        var head = GetHead();
        if (head == null)
            return null;

        const string refPrefix = "ref: refs/heads/";
        if (head.StartsWith(refPrefix, StringComparison.Ordinal))
            return head[refPrefix.Length..];

        // Detached HEAD - return first 7 characters of commit hash
        return head.Length > 7 ? head[..7] : head;
    }

    /// <summary>
    /// Gets the HEAD reference.
    /// </summary>
    private string? GetHead()
    {
        var headFile = System.IO.Path.Combine(GitDirectory, GitConsts.Files.Head);
        if (!File.Exists(headFile))
            return null;

        try
        {
            return File.ReadAllText(headFile).Trim();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Gets the actual .git directory (handles worktrees).
    /// </summary>
    private static string GetGitDirectory(string repositoryPath)
    {
        var gitPath = System.IO.Path.Combine(repositoryPath, GitConsts.Files.GitDir);

        // Handle worktrees - .git might be a file pointing to the actual git dir
        if (File.Exists(gitPath))
        {
            var content = File.ReadAllText(gitPath).Trim();
            const string gitdirPrefix = "gitdir: ";
            if (content.StartsWith(gitdirPrefix, StringComparison.Ordinal))
            {
                var relativePath = content[gitdirPrefix.Length..];
                return System.IO.Path.GetFullPath(System.IO.Path.Combine(repositoryPath, relativePath));
            }
        }

        return gitPath;
    }

    /// <summary>
    /// Gets the status of the repository.
    /// </summary>
    public async Task<GitResult> StatusAsync(CancellationToken cancellationToken = default)
    {
        return await _command.ExecuteAsync("status --porcelain", cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the list of remotes.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetRemotesAsync(CancellationToken cancellationToken = default)
    {
        var result = await _command.ExecuteAsync("remote", cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success ? result.Output : [];
    }

    /// <summary>
    /// Gets the list of branches.
    /// </summary>
    /// <param name="includeRemote">Include remote branches.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyList<string>> GetBranchesAsync(
        bool includeRemote = false,
        CancellationToken cancellationToken = default
    )
    {
        var args = includeRemote ? "branch -a" : "branch";
        var result = await _command.ExecuteAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Success)
            return [];

        return result.Output.Select(b => b.TrimStart('*', ' ')).Where(b => !string.IsNullOrWhiteSpace(b)).ToList();
    }

    /// <summary>
    /// Fetches from a remote.
    /// </summary>
    public async Task<GitResult> FetchAsync(
        string remote = "origin",
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return await _command.ExecuteAsync(GitArguments.Fetch(remote), progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pulls from a remote.
    /// </summary>
    public async Task<GitResult> PullAsync(
        string remote = "origin",
        string? branch = null,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return await _command.ExecuteAsync(GitArguments.Pull(remote, branch), progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks out a branch.
    /// </summary>
    public async Task<GitResult> CheckoutAsync(
        string branch,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return await _command.ExecuteAsync(GitArguments.Checkout(branch), progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the commit log.
    /// </summary>
    /// <param name="count">Number of commits to retrieve.</param>
    /// <param name="format">Log format (default: oneline).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyList<string>> GetLogAsync(
        int count = 10,
        string format = "oneline",
        CancellationToken cancellationToken = default
    )
    {
        var result = await _command
            .ExecuteAsync(GitArguments.Log(count, format), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.Success ? result.Output : [];
    }

    /// <summary>
    /// Marks this repository's path as a safe directory in the global Git configuration.
    /// </summary>
    public Task<GitResult> MarkAsSafeDirectoryAsync(CancellationToken cancellationToken = default)
    {
        return _command.AddSafeDirectoryAsync(Path, cancellationToken);
    }

    /// <summary>
    /// Checks if this repository's path is in the global safe.directory configuration.
    /// </summary>
    public Task<bool> IsSafeDirectoryAsync(CancellationToken cancellationToken = default)
    {
        return _command.IsSafeDirectoryAsync(Path, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _command.Dispose();
        GC.SuppressFinalize(this);
    }
}
