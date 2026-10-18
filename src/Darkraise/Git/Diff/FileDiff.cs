using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

public enum DiffLineKind
{
    Context,
    Added,
    Deleted,
    NoNewlineMarker,
}

public sealed record DiffLine(DiffLineKind Kind, int? OldLine, int? NewLine, string Text);

public sealed record DiffHunk(
    int OldStart,
    int OldCount,
    int NewStart,
    int NewCount,
    string Header,
    IReadOnlyList<DiffLine> Lines
);

public sealed record FileDiff(
    string? OldPath,
    string? NewPath,
    ChangeKind Kind,
    bool IsBinary,
    string? OldMode,
    string? NewMode,
    int? Similarity,
    IReadOnlyList<DiffHunk> Hunks,
    bool IsTruncated
);

public sealed record DiffOptions
{
    public int ContextLines { get; init; } = 3;

    public bool IgnoreWhitespace { get; init; }

    public int MaxLines { get; init; } = 5000;

    public int MaxBytes { get; init; } = 1_048_576;
}
