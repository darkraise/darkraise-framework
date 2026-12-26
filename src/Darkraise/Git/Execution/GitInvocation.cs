using System.Text;

namespace Darkraise.Git.Execution;

/// <param name="WorkingDirectory">
/// The directory git runs in; a relative path is resolved against the current directory, and an empty one means the
/// current directory itself, both read once when the run is prepared, before it queues for a scheduler slot.
/// </param>
/// <param name="Arguments">git's arguments, without the executable.</param>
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

    // The index git reads and writes instead of the repository's own (GIT_INDEX_FILE), as a full path. The runner
    // removes an inherited GIT_INDEX_FILE from every run and sets this one when it is named.
    public string? IndexFile { get; init; }

    // Expiry while git runs kills the process tree as cancellation does; Completion then throws TimeoutException. Until
    // the GitProcess is disposed, expiry after git exited still kills a descendant holding its output open, but only
    // through a containment scope (GitRunnerOptions.Containment): an exited git's tree can no longer be walked. git
    // keeps its own result. Null means no limit.
    public TimeSpan? Timeout { get; init; }

    // Copied to git's stdin while git runs, then stdin is closed; the caller owns the stream. Exclusive with
    // StandardInput.
    public Stream? StandardInputStream { get; init; }

    // RunAsync's expected output size: the output is read into one array of this size and returned as is when it fits
    // exactly. RunStreamingAsync and Start ignore it.
    public long? ExpectedOutputBytes { get; init; }

    // RunAsync stops git once its output passes this many bytes and returns the first MaxOutputBytes with IsTruncated.
    // RunStreamingAsync and Start ignore it.
    public long? MaxOutputBytes { get; init; }

    // Replaces Array.MaxLength as the uncapped output limit for this invocation only.
    internal long? OutputLimitForTest { get; init; }
}

// StandardOutput's bytes must not be changed after OutputText is read: the decoded text is cached per array.
public sealed record GitRunResult(
    IReadOnlyList<string> Arguments,
    int ExitCode,
    byte[] StandardOutput,
    string StandardError,
    TimeSpan Duration
)
{
    private readonly OutputTextCache _outputText = new();

    // A with-copy gets its own cache, so decoding through the copy never replaces the original's text. Every property
    // is copied by hand here: one added to the record and left out of this list comes back as its default from `with`.
    private GitRunResult(GitRunResult original)
    {
        Arguments = original.Arguments;
        ExitCode = original.ExitCode;
        StandardOutput = original.StandardOutput;
        StandardError = original.StandardError;
        Duration = original.Duration;
        OperationId = original.OperationId;
        IsTruncated = original.IsTruncated;
        StandardOutputBytesRead = original.StandardOutputBytesRead;
        _outputText = new OutputTextCache();
    }

    public string OperationId { get; init; } = "";

    // RunStreamingAsync's consumer stopped the run and git was killed: the output read is a prefix of the whole, and
    // ExitCode is the kill's unless git had already exited. Such a run did what its caller asked, so it succeeds.
    public bool IsTruncated { get; init; }

    // The standard output bytes RunStreamingAsync handed its consumer.
    internal long StandardOutputBytesRead { get; init; }

    public bool Success => ExitCode == 0 || IsTruncated;

    public string OutputText
    {
        get
        {
            var bytes = StandardOutput;
            if (_outputText.Entry is { } entry && ReferenceEquals(entry.Source, bytes))
                return entry.Text;
            var text = Encoding.UTF8.GetString(bytes);
            _outputText.Entry = new OutputTextEntry(bytes, text);
            return text;
        }
    }

    private sealed record OutputTextEntry(byte[] Source, string Text);

    // Equal to every other cache, so a result that has decoded its text still equals one that has not.
    private sealed class OutputTextCache
    {
        private volatile OutputTextEntry? _entry;

        public OutputTextEntry? Entry
        {
            get => _entry;
            set => _entry = value;
        }

        public override bool Equals(object? obj) => obj is OutputTextCache;

        public override int GetHashCode() => 0;
    }
}

public sealed class GitCommandException(GitRunResult result)
    : Exception(
        $"git {string.Join(' ', result.Arguments)} failed with exit code {result.ExitCode}: {result.StandardError.Trim()}"
    )
{
    public GitRunResult Result { get; } = result;
}
