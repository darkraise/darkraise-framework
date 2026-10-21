using System.Text;

namespace Darkraise.Git.Execution;

public sealed record GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments)
{
    public bool IsRead { get; init; } = true;

    public ReadOnlyMemory<byte>? StandardInput { get; init; }

    public IProgress<GitProgress>? Progress { get; init; }

    // Ties the run to its command-log entry and its askpass prompts; the runner generates one when null.
    public string? OperationId { get; init; }

    // Sends git's editor requests to the runner's editor bridge. Without it git's editor is `true`, which accepts
    // every message and to-do list unchanged, so only commands the host means to edit opt in.
    public bool UseEditor { get; init; }

    // Expiry while git runs kills the process tree as cancellation does; Completion then throws TimeoutException. Until
    // the GitProcess is disposed, expiry after git exited still kills a descendant holding its output open, and git
    // keeps its own result. Null means no limit.
    public TimeSpan? Timeout { get; init; }

    // Copied to git's stdin while git runs, then stdin is closed; the caller owns the stream. Exclusive with
    // StandardInput.
    public Stream? StandardInputStream { get; init; }
}

public sealed record GitRunResult(
    IReadOnlyList<string> Arguments,
    int ExitCode,
    byte[] StandardOutput,
    string StandardError,
    TimeSpan Duration
)
{
    public string OperationId { get; init; } = "";

    public bool Success => ExitCode == 0;

    public string OutputText => Encoding.UTF8.GetString(StandardOutput);
}

public sealed class GitCommandException(GitRunResult result)
    : Exception(
        $"git {string.Join(' ', result.Arguments)} failed with exit code {result.ExitCode}: {result.StandardError.Trim()}"
    )
{
    public GitRunResult Result { get; } = result;
}
