namespace Darkraise.Win32UI.Controls.Diff;

/// <summary>How a current line differs from the baseline (drives the change-gutter marker).</summary>
public enum ChangeKind
{
    None,
    Added,
    Modified,
    Deleted,
}

/// <summary>
/// One contiguous difference between a baseline and the current document: <c>CurCount</c> current lines starting
/// at <c>CurStart</c> replace <c>BaseCount</c> baseline lines starting at <c>BaseStart</c>. A pure insertion has
/// BaseCount 0; a pure deletion has CurCount 0 (the deleted lines sat just before CurStart).
/// </summary>
public readonly record struct DiffHunk(int CurStart, int CurCount, int BaseStart, int BaseCount)
{
    public ChangeKind Kind =>
        CurCount == 0 ? ChangeKind.Deleted
        : BaseCount == 0 ? ChangeKind.Added
        : ChangeKind.Modified;
}
