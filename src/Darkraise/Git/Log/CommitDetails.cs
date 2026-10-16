namespace Darkraise.Git.Log;

public enum ChangeKind
{
    Added,
    Modified,
    Deleted,
    Renamed,
    Copied,
    TypeChanged,
    Unmerged,
    Unknown,
}

public sealed record FileChange(ChangeKind Kind, string Path, string? OldPath = null, int? Similarity = null);

public sealed record CommitDetails(string Sha, string Message, IReadOnlyList<FileChange> Changes);
