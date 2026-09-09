namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;

/// <summary>
/// The two keymaps this editor ships. Neither is written to a settings file by framework code: an
/// application picks one, adds the user's overrides on top, and applies the result through
/// <see cref="CodeDisplay.ApplyBindings"/>.
/// <para>
/// A command absent from a preset is UNBOUND in it, not unavailable: it keeps its registry entry,
/// its name and its place in a settings page, and a user can assign it a chord.
/// </para>
/// </summary>
public static class CodeEditorKeymapPresets
{
    /// <summary>
    /// The bindings this editor has always had, written down as exact chords.
    /// <para>
    /// The chords it actually MATCHES stay broader than this: <c>Ctrl+C</c> has never meant "Ctrl and
    /// no other modifier" here, so Ctrl+Shift+C still copies. This list is the canonical spelling of
    /// each binding — what a settings page shows and what a tooltip prints — and installing it changes
    /// nothing, because the broad predicates continue to run underneath for every command the user has
    /// not reassigned. Narrowing them to exactly these chords would silently retrain every user whose
    /// fingers add Shift, which is why <see cref="VisualStudio2022"/> is a separate map rather than a
    /// reinterpretation of this one.
    /// </para>
    /// </summary>
    public static IReadOnlyList<CodeEditorBinding> Current { get; } =
        [
            Bind(CodeEditorCommand.ShowSignatureHelp, "Ctrl+Shift+Space"),
            Bind(CodeEditorCommand.ShowGoToSymbol, "Ctrl+Shift+O"),
            Bind(CodeEditorCommand.NextDiagnostic, "F8"),
            Bind(CodeEditorCommand.PreviousDiagnostic, "Shift+F8"),
            Bind(CodeEditorCommand.NextChange, "Alt+F5"),
            Bind(CodeEditorCommand.PreviousChange, "Shift+Alt+F5"),
            Bind(CodeEditorCommand.TriggerCompletion, "Ctrl+Space"),
            Bind(CodeEditorCommand.ShowCodeActions, "Ctrl+."),
            Bind(CodeEditorCommand.ToggleBookmark, "Ctrl+F2"),
            Bind(CodeEditorCommand.NextBookmark, "Alt+F2"),
            Bind(CodeEditorCommand.PreviousBookmark, "Shift+F2"),
            Bind(CodeEditorCommand.BeginRename, "F2"),
            Bind(CodeEditorCommand.Copy, "Ctrl+C"),
            Bind(CodeEditorCommand.Cut, "Ctrl+X"),
            Bind(CodeEditorCommand.Paste, "Ctrl+V"),
            Bind(CodeEditorCommand.Undo, "Ctrl+Z"),
            Bind(CodeEditorCommand.Redo, "Ctrl+Y"),
            Bind(CodeEditorCommand.Redo, "Ctrl+Shift+Z"),
            Bind(CodeEditorCommand.SelectAll, "Ctrl+A"),
            Bind(CodeEditorCommand.ZoomIn, "Ctrl+="),
            Bind(CodeEditorCommand.ZoomIn, "Ctrl+NumpadAdd"),
            Bind(CodeEditorCommand.ZoomOut, "Ctrl+-"),
            Bind(CodeEditorCommand.ZoomOut, "Ctrl+NumpadSubtract"),
            Bind(CodeEditorCommand.ResetZoom, "Ctrl+0"),
            Bind(CodeEditorCommand.ToggleWordWrap, "Alt+Z"),
            Bind(CodeEditorCommand.ToggleLineComment, "Ctrl+/"),
            Bind(CodeEditorCommand.ToggleBlockComment, "Shift+Alt+A"),
            Bind(CodeEditorCommand.Find, "Ctrl+F"),
            Bind(CodeEditorCommand.Replace, "Ctrl+H"),
            Bind(CodeEditorCommand.GoToLine, "Ctrl+G"),
            Bind(CodeEditorCommand.AddNextOccurrence, "Ctrl+D"),
            Bind(CodeEditorCommand.SelectAllOccurrences, "Ctrl+Shift+L"),
            Bind(CodeEditorCommand.SelectCurrentLine, "Ctrl+L"),
            Bind(CodeEditorCommand.FindNext, "F3"),
            Bind(CodeEditorCommand.FindPrevious, "Shift+F3"),
            Bind(CodeEditorCommand.JumpToMatchingBracket, "Ctrl+]"),
            Bind(CodeEditorCommand.SelectToMatchingBracket, "Ctrl+Shift+]"),
            Bind(CodeEditorCommand.Indent, "Tab"),
            Bind(CodeEditorCommand.Outdent, "Shift+Tab"),
            Bind(CodeEditorCommand.DeleteWordBackward, "Ctrl+Backspace"),
            Bind(CodeEditorCommand.DeleteWordForward, "Ctrl+Delete"),
            Bind(CodeEditorCommand.InsertLineAbove, "Ctrl+Shift+Enter"),
            Bind(CodeEditorCommand.InsertLineBelow, "Ctrl+Enter"),
            Bind(CodeEditorCommand.TransposeChars, "Ctrl+T"),
            Bind(CodeEditorCommand.AddCaretAbove, "Ctrl+Alt+Up"),
            Bind(CodeEditorCommand.AddCaretBelow, "Ctrl+Alt+Down"),
            Bind(CodeEditorCommand.DuplicateLinesAbove, "Shift+Alt+Up"),
            Bind(CodeEditorCommand.DuplicateLinesBelow, "Shift+Alt+Down"),
            Bind(CodeEditorCommand.MoveLineUp, "Alt+Up"),
            Bind(CodeEditorCommand.MoveLineDown, "Alt+Down"),
            Bind(CodeEditorCommand.DeleteLines, "Ctrl+Shift+K"),
            Bind(CodeEditorCommand.JoinLines, "Ctrl+J"),
            Bind(CodeEditorCommand.ExpandSelection, "Shift+Alt+Right"),
            Bind(CodeEditorCommand.ShrinkSelection, "Shift+Alt+Left"),
        ];

    /// <summary>
    /// Visual Studio 2022's General profile, for the editor commands this control has. Solution,
    /// build, debug and navigation-history shortcuts are deliberately absent: the application has
    /// nothing to bind them to, and a shortcut listed as working that does nothing is worse than one
    /// that is not listed.
    /// <para>
    /// Three of Visual Studio's meanings differ from this editor's own and the difference is the
    /// point of the preset: Ctrl+D duplicates rather than adding a caret, Ctrl+L cuts the line rather
    /// than selecting it, and Ctrl+Shift+L deletes lines rather than selecting every occurrence. The
    /// multi-caret commands move to Shift+Alt+. and Shift+Alt+; where Visual Studio puts them.
    /// </para>
    /// <para>
    /// Source: Microsoft, "Default keyboard shortcuts in Visual Studio" (General profile), consulted
    /// 2026-09-09. Editor actions are adapted to this control's semantics, not claimed to reproduce
    /// the Visual Studio IDE.
    /// </para>
    /// </summary>
    public static IReadOnlyList<CodeEditorBinding> VisualStudio2022 { get; } =
        [
            Bind(CodeEditorCommand.Undo, "Ctrl+Z"),
            Bind(CodeEditorCommand.Redo, "Ctrl+Y"),
            Bind(CodeEditorCommand.Redo, "Ctrl+Shift+Z"),
            Bind(CodeEditorCommand.Copy, "Ctrl+C"),
            Bind(CodeEditorCommand.Cut, "Ctrl+X"),
            Bind(CodeEditorCommand.Paste, "Ctrl+V"),
            Bind(CodeEditorCommand.SelectAll, "Ctrl+A"),
            Bind(CodeEditorCommand.Find, "Ctrl+F"),
            Bind(CodeEditorCommand.Replace, "Ctrl+H"),
            Bind(CodeEditorCommand.GoToLine, "Ctrl+G"),
            Bind(CodeEditorCommand.FindNext, "F3"),
            Bind(CodeEditorCommand.FindPrevious, "Shift+F3"),
            Bind(CodeEditorCommand.TriggerCompletion, "Ctrl+Space"),
            Bind(CodeEditorCommand.TriggerCompletion, "Ctrl+J"),
            Bind(CodeEditorCommand.ShowSignatureHelp, "Ctrl+Shift+Space"),
            Bind(CodeEditorCommand.ShowCodeActions, "Ctrl+."),
            Bind(CodeEditorCommand.BeginRename, "Ctrl+R", "Ctrl+R"),
            Bind(CodeEditorCommand.CommentSelection, "Ctrl+K", "Ctrl+C"),
            Bind(CodeEditorCommand.UncommentSelection, "Ctrl+K", "Ctrl+U"),
            Bind(CodeEditorCommand.ToggleLineComment, "Ctrl+/"),
            Bind(CodeEditorCommand.ToggleWordWrap, "Ctrl+E", "Ctrl+W"),
            Bind(CodeEditorCommand.ToggleBookmark, "Ctrl+K", "Ctrl+K"),
            Bind(CodeEditorCommand.ClearBookmarks, "Ctrl+K", "Ctrl+L"),
            Bind(CodeEditorCommand.NextBookmark, "Ctrl+K", "Ctrl+N"),
            Bind(CodeEditorCommand.PreviousBookmark, "Ctrl+K", "Ctrl+P"),
            Bind(CodeEditorCommand.DuplicateLine, "Ctrl+D"),
            Bind(CodeEditorCommand.CutLine, "Ctrl+L"),
            Bind(CodeEditorCommand.DeleteLines, "Ctrl+Shift+L"),
            Bind(CodeEditorCommand.AddNextOccurrence, "Shift+Alt+."),
            Bind(CodeEditorCommand.SelectAllOccurrences, "Shift+Alt+;"),
            Bind(CodeEditorCommand.InsertLineAbove, "Ctrl+Enter"),
            Bind(CodeEditorCommand.InsertLineBelow, "Ctrl+Shift+Enter"),
            Bind(CodeEditorCommand.MoveLineUp, "Alt+Up"),
            Bind(CodeEditorCommand.MoveLineDown, "Alt+Down"),
            Bind(CodeEditorCommand.ToggleFold, "Ctrl+M", "Ctrl+M"),
            Bind(CodeEditorCommand.ToggleAllFolds, "Ctrl+M", "Ctrl+L"),
            Bind(CodeEditorCommand.FoldAll, "Ctrl+M", "Ctrl+A"),
            Bind(CodeEditorCommand.UnfoldAll, "Ctrl+M", "Ctrl+X"),
            Bind(CodeEditorCommand.MakeLowercase, "Ctrl+U"),
            Bind(CodeEditorCommand.MakeUppercase, "Ctrl+Shift+U"),
            Bind(CodeEditorCommand.JumpToMatchingBracket, "Ctrl+]"),
            Bind(CodeEditorCommand.SelectToMatchingBracket, "Ctrl+Shift+]"),
            Bind(CodeEditorCommand.Indent, "Tab"),
            Bind(CodeEditorCommand.Outdent, "Shift+Tab"),
            Bind(CodeEditorCommand.DeleteWordBackward, "Ctrl+Backspace"),
            Bind(CodeEditorCommand.DeleteWordForward, "Ctrl+Delete"),
            Bind(CodeEditorCommand.ExpandSelection, "Shift+Alt+="),
            Bind(CodeEditorCommand.ShrinkSelection, "Shift+Alt+-"),
        ];

    /// <summary>The bindings of one preset.</summary>
    public static IReadOnlyList<CodeEditorBinding> For(CodeEditorPreset preset) =>
        preset switch
        {
            CodeEditorPreset.VisualStudio2022 => VisualStudio2022,
            _ => Current,
        };

    // Parsed rather than spelled as virtual-key codes: a table written in the form the user reads is
    // a table a reviewer can check against Microsoft's page, and KeyChord.Parse is strict enough that
    // a typo throws here rather than becoming a different shortcut.
    private static CodeEditorBinding Bind(CodeEditorCommand command, string chord) => new(command, new KeySequence(KeyChord.Parse(chord)));

    private static CodeEditorBinding Bind(CodeEditorCommand command, string first, string second) =>
        new(command, new KeySequence(KeyChord.Parse(first), KeyChord.Parse(second)));
}
