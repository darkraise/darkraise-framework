namespace Darkraise.Git.Conflicts;

// Which index stages exist: 1 base, 2 ours, 3 theirs. A side that deleted the file has no stage.
public sealed record ConflictFile(string Path, bool HasBase, bool HasOurs, bool HasTheirs);

// The raw blob of each stage (repository form, before any end-of-line conversion); null when the stage is absent.
public sealed record ConflictStages(byte[]? Base, byte[]? Ours, byte[]? Theirs);

public enum ConflictRegionKind
{
    Common,
    Conflict,
}

// Lines carry no terminators. A Common region holds the merged text in all three lists.
public sealed record ConflictRegion(
    ConflictRegionKind Kind,
    IReadOnlyList<string> Ours,
    IReadOnlyList<string> Base,
    IReadOnlyList<string> Theirs
);

// LineEnding ("\n" or "\r\n") is the one the work-tree file uses, for joining a resolution's lines.
public sealed record ConflictDocument(string Path, IReadOnlyList<ConflictRegion> Regions, string LineEnding);

public sealed class BinaryConflictException(string path)
    : Exception($"'{path}' is a binary file, so its conflict cannot be shown as text; take one side instead.")
{
    public string Path { get; } = path;
}
