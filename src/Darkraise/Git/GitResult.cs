namespace Darkraise.Git;

/// <summary>
/// Represents the result of a Git command execution.
/// </summary>
public sealed class GitResult
{
    /// <summary>
    /// Gets the exit code of the Git command.
    /// </summary>
    public int ExitCode { get; init; }

    /// <summary>
    /// Gets the standard output lines from the Git command.
    /// </summary>
    public IReadOnlyList<string> Output { get; init; } = [];

    /// <summary>
    /// Gets the standard error lines from the Git command.
    /// </summary>
    public IReadOnlyList<string> Error { get; init; } = [];

    /// <summary>
    /// Gets whether the command completed successfully.
    /// </summary>
    public bool Success => ExitCode == 0;

    /// <summary>
    /// Gets the combined output as a single string.
    /// </summary>
    public string OutputText => string.Join(Environment.NewLine, Output);

    /// <summary>
    /// Gets the combined error as a single string.
    /// </summary>
    public string ErrorText => string.Join(Environment.NewLine, Error);

    /// <summary>
    /// Creates a successful result with the specified output.
    /// </summary>
    public static GitResult Succeeded(IReadOnlyList<string> output) =>
        new()
        {
            ExitCode = 0,
            Output = output,
            Error = [],
        };

    /// <summary>
    /// Creates a failed result with the specified exit code and error.
    /// </summary>
    public static GitResult Failed(int exitCode, IReadOnlyList<string> error) =>
        new()
        {
            ExitCode = exitCode,
            Output = [],
            Error = error,
        };
}

/// <summary>
/// Reporter for Git execution progress.
/// </summary>
public sealed record GitProgressReporter(ProgressStatus Status, string? Message = null, string? RepositoryName = null)
    : Reporter(Status, Message: Message);
