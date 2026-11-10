using System.Text;

namespace Darkraise.Git.Execution;

public sealed record GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments)
{
    public bool IsRead { get; init; } = true;

    public ReadOnlyMemory<byte>? StandardInput { get; init; }

    public IProgress<GitProgress>? Progress { get; init; }

    // Ties the run to its command-log entry and its askpass prompts; the runner generates one when null or empty.
    public string? OperationId { get; init; }

    // Sends git's editor requests to the runner's editor bridge. Without it git's editor is `true`, which accepts
    // every message and to-do list unchanged, so only commands the host means to edit opt in.
    public bool UseEditor { get; init; }

    // Expiry while git runs kills the process tree as cancellation does; Completion then throws TimeoutException. Until
    // the GitProcess is disposed, expiry after git exited still kills a descendant holding its output open, but only
    // through a containment scope (GitRunnerOptions.Containment): an exited git's tree can no longer be walked. git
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

    // RunStreamingAsync's consumer stopped the run and git was killed: the output read is a prefix of the whole, and
    // ExitCode is the kill's unless git had already exited. Such a run did what its caller asked, so it succeeds.
    public bool IsTruncated { get; init; }

    // The standard output bytes RunStreamingAsync handed its consumer.
    internal long StandardOutputBytesRead { get; init; }

    public bool Success => ExitCode == 0 || IsTruncated;

    public string OutputText => Encoding.UTF8.GetString(StandardOutput);
}

public sealed class GitCommandException(GitRunResult result)
    : Exception(
        $"git {string.Join(' ', result.Arguments)} failed with exit code {result.ExitCode}: {result.StandardError.Trim()}"
    )
{
    public GitRunResult Result { get; } = result;
}
