using System.Text;

namespace Darkraise.Git.Execution;

public sealed record GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments)
{
    public bool IsRead { get; init; } = true;

    public ReadOnlyMemory<byte>? StandardInput { get; init; }

    public IProgress<GitProgress>? Progress { get; init; }
}

public sealed record GitRunResult(
    IReadOnlyList<string> Arguments,
    int ExitCode,
    byte[] StandardOutput,
    string StandardError,
    TimeSpan Duration
)
{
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
