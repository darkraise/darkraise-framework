using System.Collections.Concurrent;
using System.Diagnostics;

namespace Darkraise.Git;

/// <summary>
/// Executes Git commands via the command line.
/// </summary>
public sealed class GitCommand : IDisposable
{
    private readonly ConcurrentDictionary<int, Process> _processes = new();
    private readonly string _workingDirectory;
    private readonly string? _repositoryName;
    private readonly string _gitPath;
    private bool _disposed;

    /// <summary>
    /// Creates a new GitCommand instance using the installed Git executable.
    /// </summary>
    /// <param name="workingDirectory">The working directory for Git operations.</param>
    /// <param name="repositoryName">Optional name for the repository (used in progress reporting).</param>
    public GitCommand(string workingDirectory, string? repositoryName = null)
        : this(
            GitHelper.GetInstalledGitPath() ?? throw new FileNotFoundException("Git executable not found. Please install Git."),
            workingDirectory,
            repositoryName
        ) { }

    /// <summary>
    /// Creates a new GitCommand instance with a specific Git executable path.
    /// </summary>
    /// <param name="gitExecutablePath">Path to the Git executable.</param>
    /// <param name="workingDirectory">The working directory for Git operations.</param>
    /// <param name="repositoryName">Optional name for the repository (used in progress reporting).</param>
    public GitCommand(string gitExecutablePath, string workingDirectory, string? repositoryName = null)
    {
        if (string.IsNullOrEmpty(gitExecutablePath) || !File.Exists(gitExecutablePath))
            throw new FileNotFoundException("Git executable not found.", gitExecutablePath);

        _gitPath = gitExecutablePath;
        _workingDirectory = workingDirectory ?? throw new ArgumentNullException(nameof(workingDirectory));
        _repositoryName = repositoryName;
    }

    /// <summary>
    /// Gets the working directory for Git operations.
    /// </summary>
    public string WorkingDirectory => _workingDirectory;

    /// <summary>
    /// Gets the repository name.
    /// </summary>
    public string? RepositoryName => _repositoryName;

    /// <summary>
    /// Executes a Git command synchronously and returns the result.
    /// </summary>
    /// <param name="arguments">The Git command arguments.</param>
    /// <param name="timeout">Optional timeout in milliseconds. Default is 30 seconds.</param>
    /// <returns>The result of the Git command.</returns>
    public GitResult Execute(string arguments, int timeout = 30000)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(arguments))
            return GitResult.Failed(-1, ["No command arguments provided"]);

        var output = new List<string>();
        var error = new List<string>();

        using var process = CreateProcess(arguments);

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                output.Add(e.Data);
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                error.Add(e.Data);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (!process.WaitForExit(timeout))
        {
            process.Kill();
            return GitResult.Failed(-1, ["Command timed out"]);
        }

        process.WaitForExit(); // Ensure async reads complete

        return new GitResult
        {
            ExitCode = process.ExitCode,
            Output = output,
            Error = error,
        };
    }

    /// <summary>
    /// Executes a Git command asynchronously and returns the result.
    /// </summary>
    /// <param name="arguments">The Git command arguments.</param>
    /// <param name="progress">Optional progress reporter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result of the Git command.</returns>
    public async Task<GitResult> ExecuteAsync(
        string arguments,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(arguments))
        {
            progress?.Report(new GitProgressReporter(ProgressStatus.Failed, "No command arguments provided", _repositoryName));
            return GitResult.Failed(-1, ["No command arguments provided"]);
        }

        progress?.Report(new GitProgressReporter(ProgressStatus.Started, $"Executing: git {arguments}", _repositoryName));

        var output = new List<string>();
        var error = new List<string>();

        using var process = CreateProcess(arguments);

        // Recorded only after a successful Start(). Reading process.Id in the finally below
        // throws when the process never started, which would replace the real failure with a
        // confusing InvalidOperationException.
        int? processId = null;

        try
        {
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null)
                {
                    output.Add(e.Data);
                    progress?.Report(new GitProgressReporter(ProgressStatus.Running, e.Data, _repositoryName));
                }
            };

            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                {
                    error.Add(e.Data);
                    progress?.Report(new GitProgressReporter(ProgressStatus.Running, e.Data, _repositoryName));
                }
            };

            process.Start();
            processId = process.Id;
            _processes.TryAdd(processId.Value, process);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            var status = process.ExitCode == 0 ? ProgressStatus.Completed : ProgressStatus.Failed;
            progress?.Report(
                new GitProgressReporter(status, $"Command completed with exit code {process.ExitCode}", _repositoryName)
            );

            return new GitResult
            {
                ExitCode = process.ExitCode,
                Output = output,
                Error = error,
            };
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch
            {
                // Ignore errors when killing process
            }

            progress?.Report(new GitProgressReporter(ProgressStatus.Cancelled, "Command cancelled", _repositoryName));
            throw;
        }
        finally
        {
            if (processId.HasValue)
                _processes.TryRemove(processId.Value, out _);
        }
    }

    /// <summary>
    /// Executes a Git command asynchronously with filtering options.
    /// </summary>
    /// <param name="arguments">The Git command arguments.</param>
    /// <param name="outputFilter">Optional filter for output lines.</param>
    /// <param name="progress">Optional progress reporter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Filtered output lines.</returns>
    public async Task<IReadOnlyList<string>> ExecuteFilteredAsync(
        string arguments,
        Func<string, bool>? outputFilter = null,
        IProgress<GitProgressReporter>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        var result = await ExecuteAsync(arguments, progress, cancellationToken).ConfigureAwait(false);

        if (!result.Success)
            return [];

        return outputFilter != null ? result.Output.Where(outputFilter).ToList() : result.Output.ToList();
    }

    private Process CreateProcess(string arguments)
    {
        return new Process
        {
            StartInfo = new ProcessStartInfo(_gitPath, arguments)
            {
                WorkingDirectory = _workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            },
            EnableRaisingEvents = true,
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        foreach (var (_, process) in _processes)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
                process.Dispose();
            }
            catch
            {
                // Ignore disposal errors
            }
        }
        _processes.Clear();
    }
}
