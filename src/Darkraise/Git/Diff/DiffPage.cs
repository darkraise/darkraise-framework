namespace Darkraise.Git.Diff;

// What one page of a diff may keep. Its first file is kept whatever its size, up to DiffOptions' limits for one file.
public sealed record DiffPageBudget(int MaxLines, int MaxBytes);

// Complete is false when files remain after the page; the next page starts with the first change Files does not hold.
public sealed record DiffPage(IReadOnlyList<FileDiff> Files, bool Complete);

// What a page has kept and read so far, over every git run that fills it. A truncated file adds no kept lines or bytes.
internal sealed class DiffPageTally(DiffPageBudget budget)
{
    // Git's output is read up to this many times the budget's bytes, so a run of truncated files still ends the page.
    internal const int ScanMultiple = 8;

    internal DiffPageBudget Budget { get; } = budget;

    internal long KeptLines { get; private set; }

    internal long KeptBytes { get; private set; }

    internal long ScannedBytes { get; set; }

    internal int FilesKept { get; private set; }

    internal long ScanLimit => (long)ScanMultiple * Budget.MaxBytes;

    internal bool HasRoomFor(long lines, long bytes) =>
        KeptLines + lines <= Budget.MaxLines && KeptBytes + bytes <= Budget.MaxBytes;

    internal void Keep(long lines, long bytes)
    {
        KeptLines += lines;
        KeptBytes += bytes;
        FilesKept++;
    }
}
