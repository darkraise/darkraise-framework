namespace Darkraise.Git;

/// <summary>
/// Represents a working directory that may contain Git repositories.
/// </summary>
public class GitWorkingDirectory
{
    private readonly string _rootPath;

    /// <summary>
    /// Creates a new GitWorkingDirectory instance.
    /// </summary>
    /// <param name="rootPath">The root directory to work with.</param>
    public GitWorkingDirectory(string rootPath)
    {
        if (string.IsNullOrEmpty(rootPath))
            throw new ArgumentNullException(nameof(rootPath));

        if (!Directory.Exists(rootPath))
            throw new DirectoryNotFoundException($"Directory not found: {rootPath}");

        _rootPath = rootPath;
    }

    /// <summary>
    /// Gets the root path.
    /// </summary>
    public string RootPath => _rootPath;

    /// <summary>
    /// Scans for Git repositories in the working directory.
    /// </summary>
    /// <param name="maxDepth">Maximum depth to scan (0 = root only, -1 = unlimited).</param>
    /// <param name="progress">Progress reporter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A list of discovered repositories.</returns>
    public async Task<IReadOnlyList<GitRepository>> ScanAsync(
        int maxDepth = -1,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return await Task.Run(
                () =>
                {
                    var repositories = new List<GitRepository>();

                    progress?.Report(new GitProgressReporter(ProgressStatus.Started, $"Scanning {_rootPath}..."));

                    try
                    {
                        ScanDirectory(_rootPath, 0, maxDepth, repositories, progress, cancellationToken);
                        progress?.Report(
                            new GitProgressReporter(ProgressStatus.Completed, $"Found {repositories.Count} repositories")
                        );
                    }
                    catch (OperationCanceledException)
                    {
                        progress?.Report(new GitProgressReporter(ProgressStatus.Cancelled, "Scan cancelled"));
                        throw;
                    }

                    return repositories;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Scans for Git repositories synchronously.
    /// </summary>
    /// <param name="maxDepth">Maximum depth to scan (0 = root only, -1 = unlimited).</param>
    /// <returns>A list of discovered repositories.</returns>
    public IReadOnlyList<GitRepository> Scan(int maxDepth = -1)
    {
        var repositories = new List<GitRepository>();
        ScanDirectory(_rootPath, 0, maxDepth, repositories, null, CancellationToken.None);
        return repositories;
    }

    /// <summary>
    /// Gets all repository paths without opening them.
    /// </summary>
    /// <param name="maxDepth">Maximum depth to scan.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A list of repository paths.</returns>
    public IEnumerable<string> EnumerateRepositoryPaths(int maxDepth = -1, CancellationToken cancellationToken = default)
    {
        return EnumerateGitDirectories(_rootPath, 0, maxDepth, cancellationToken);
    }

    /// <summary>
    /// Initializes a new Git repository in the working directory.
    /// </summary>
    /// <param name="name">Name of the repository (subdirectory).</param>
    /// <param name="bare">Create a bare repository.</param>
    /// <param name="initialBranch">Initial branch name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created repository.</returns>
    public async Task<GitRepository> InitAsync(
        string? name = null,
        bool bare = false,
        string? initialBranch = null,
        CancellationToken cancellationToken = default
    )
    {
        var targetPath = string.IsNullOrEmpty(name) ? _rootPath : Path.Combine(_rootPath, name);

        if (!Directory.Exists(targetPath))
            Directory.CreateDirectory(targetPath);

        using var command = new GitCommand(targetPath);
        var result = await command
            .ExecuteAsync(GitArguments.Init(bare: bare, initialBranch: initialBranch), cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success)
            throw new InvalidOperationException($"Failed to initialize repository: {result.ErrorText}");

        return new GitRepository(targetPath);
    }

    /// <summary>
    /// Clones a repository into the working directory.
    /// </summary>
    /// <param name="url">The repository URL to clone.</param>
    /// <param name="name">Optional directory name (defaults to repository name).</param>
    /// <param name="branch">Optional branch to clone.</param>
    /// <param name="depth">Optional depth for shallow clone.</param>
    /// <param name="progress">Progress reporter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The cloned repository.</returns>
    public async Task<GitRepository> CloneAsync(
        string url,
        string? name = null,
        string? branch = null,
        int? depth = null,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        using var command = new GitCommand(_rootPath);
        var result = await command
            .ExecuteAsync(GitArguments.Clone(url, name, branch, depth), progress, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success)
            throw new InvalidOperationException($"Failed to clone repository: {result.ErrorText}");

        // Determine the cloned directory name
        var repoName = name ?? GetRepoNameFromUrl(url);
        var repoPath = Path.Combine(_rootPath, repoName);

        return new GitRepository(repoPath);
    }

    private static void ScanDirectory(
        string directory,
        int currentDepth,
        int maxDepth,
        List<GitRepository> repositories,
        IProgress<GitProgressReporter>? progress,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (GitHelper.IsGitRepository(directory))
        {
            try
            {
                var repo = new GitRepository(directory);
                repositories.Add(repo);
                progress?.Report(new GitProgressReporter(ProgressStatus.Running, $"Found: {repo.Name}", repo.Name));
            }
            catch
            {
                // Skip invalid repositories
            }
            return; // Don't scan inside git repositories
        }

        if (maxDepth >= 0 && currentDepth >= maxDepth)
            return;

        try
        {
            foreach (var subDir in Directory.EnumerateDirectories(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var dirName = Path.GetFileName(subDir);

                // Skip hidden directories and common non-repository directories
                if (dirName.StartsWith('.') || IsExcludedDirectory(dirName))
                    continue;

                ScanDirectory(subDir, currentDepth + 1, maxDepth, repositories, progress, cancellationToken);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Skip directories we can't access
        }
        catch (DirectoryNotFoundException)
        {
            // Directory was deleted during scan
        }
    }

    private static IEnumerable<string> EnumerateGitDirectories(
        string directory,
        int currentDepth,
        int maxDepth,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (GitHelper.IsGitRepository(directory))
        {
            yield return directory;
            yield break;
        }

        if (maxDepth >= 0 && currentDepth >= maxDepth)
            yield break;

        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.EnumerateDirectories(directory);
        }
        catch
        {
            yield break;
        }

        foreach (var subDir in subDirs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var dirName = Path.GetFileName(subDir);

            if (dirName.StartsWith('.') || IsExcludedDirectory(dirName))
                continue;

            foreach (var repo in EnumerateGitDirectories(subDir, currentDepth + 1, maxDepth, cancellationToken))
            {
                yield return repo;
            }
        }
    }

    private static bool IsExcludedDirectory(string name)
    {
        // Common directories to skip
        return name
            is "node_modules"
                or "bin"
                or "obj"
                or "packages"
                or "vendor"
                or "__pycache__"
                or "target"
                or "build"
                or "dist"
                or "out"
                or ".vs"
                or ".idea"
                or ".vscode";
    }

    private static string GetRepoNameFromUrl(string url)
    {
        // Handle both HTTPS and SSH URLs
        var lastSlash = url.LastIndexOf('/');
        var name = lastSlash >= 0 ? url[(lastSlash + 1)..] : url;

        // Remove .git extension
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];

        return name;
    }
}
