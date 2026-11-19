namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Every editor action a keymap can bind, named once so a binding, a menu item and a tooltip all
/// refer to the same thing. The members are stable identifiers: a settings file stores them by name,
/// so one may be added but none renamed or reordered out of meaning.
/// <para>
/// A member is not a promise that <see cref="CodeDisplay"/> can run it — ask
/// <see cref="CodeDisplay.CanExecuteCommand"/>. A command with no implementation yet, or one a
/// read-only editor refuses, answers false and stays bindable.
/// </para>
/// </summary>
public enum CodeEditorCommand
{
    ShowSignatureHelp,
    ShowGoToSymbol,
    NextDiagnostic,
    PreviousDiagnostic,
    NextChange,
    PreviousChange,
    TriggerCompletion,

    /// <summary>Opens at the caret what hovering the pointer there would show: the diagnostic first, else the
    /// symbol's description from the hover providers.</summary>
    ShowHoverAtCaret,
    ShowCodeActions,
    ToggleBookmark,
    NextBookmark,
    PreviousBookmark,
    BeginRename,
    Copy,
    Cut,
    Paste,
    Undo,
    Redo,
    SelectAll,
    ZoomIn,
    ZoomOut,
    ResetZoom,
    ToggleWordWrap,
    ToggleLineComment,
    ToggleBlockComment,
    Find,
    Replace,
    GoToLine,
    AddNextOccurrence,
    SelectAllOccurrences,
    SelectCurrentLine,
    FindNext,
    FindPrevious,
    Dismiss,
    JumpToMatchingBracket,
    SelectToMatchingBracket,
    Indent,
    Outdent,
    DeleteWordBackward,
    DeleteWordForward,
    InsertLineAbove,
    InsertLineBelow,
    TransposeChars,
    AddCaretAbove,
    AddCaretBelow,
    MoveLineUp,
    MoveLineDown,
    DuplicateLinesAbove,
    DuplicateLinesBelow,
    DeleteLines,
    JoinLines,
    ExpandSelection,
    ShrinkSelection,
    ToggleFold,
    FoldAll,
    UnfoldAll,
    MakeUppercase,
    MakeLowercase,
    TrimTrailingWhitespace,
    ClearBookmarks,
    DuplicateLine,
    CommentSelection,
    UncommentSelection,
    CutLine,
    ToggleAllFolds,
    GoToDefinition,
}
