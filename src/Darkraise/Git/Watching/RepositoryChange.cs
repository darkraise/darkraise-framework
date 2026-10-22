namespace Darkraise.Git.Watching;

[Flags]
public enum RepositoryChangeKind
{
    None = 0,
    Refs = 1,
    Head = 2,
    Index = 4,
    WorkingTree = 8,
    Config = 16,
    OperationState = 32,
    Objects = 64,
    Full = 128,

    // Only refs under RepositoryWatcherOptions.PrivateRefPrefixes changed; Refs is not set for them.
    PrivateRefs = 256,
}

public sealed class RepositoryChangedEventArgs(RepositoryChangeKind kinds) : EventArgs
{
    public RepositoryChangeKind Kinds { get; } = kinds;
}

public sealed record RepositoryWatcherOptions
{
    public TimeSpan Debounce { get; init; } = TimeSpan.FromMilliseconds(300);

    public TimeSpan PollingInterval { get; init; } = TimeSpan.FromSeconds(5);

    // Each entry has the form "refs/<name>/". Polling mode cannot tell these refs apart and reports Refs.
    public IReadOnlyList<string> PrivateRefPrefixes { get; init; } = [];
}
