namespace Darkraise.Win32UI.Controls.Editing;

/// <summary>
/// A single text replacement expressed in document coordinates: replace the range
/// [<see cref="StartLine"/>,<see cref="StartColumn"/>)–[<see cref="EndLine"/>,<see cref="EndColumn"/>) with
/// <see cref="NewText"/>. An insertion is an empty range (start == end); a deletion is empty text. Several
/// edits applied together (rename, a quick fix) are committed as one undo unit via
/// <see cref="CodeDisplay.ApplyEdits"/>, which orders them bottom-to-top so earlier edits don't shift later ones.
/// </summary>
public sealed class CodeTextEdit
{
    public required int StartLine { get; init; }

    public required int StartColumn { get; init; }

    /// <summary>End line; defaults to <see cref="StartLine"/> for a single-line edit.</summary>
    public int EndLine { get; init; } = -1;

    /// <summary>Exclusive end column; defaults to <see cref="StartColumn"/> (an insertion).</summary>
    public int EndColumn { get; init; } = -1;

    public required string NewText { get; init; }

    /// <summary>Resolved end line — <see cref="StartLine"/> when <see cref="EndLine"/> was left unset.</summary>
    public int ResolvedEndLine => EndLine < 0 ? StartLine : EndLine;

    /// <summary>Resolved end column — <see cref="StartColumn"/> when <see cref="EndColumn"/> was left unset.</summary>
    public int ResolvedEndColumn => EndColumn < 0 ? StartColumn : EndColumn;
}
