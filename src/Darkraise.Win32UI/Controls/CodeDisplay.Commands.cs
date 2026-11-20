namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// The command registry: one place that says what every <see cref="CodeEditorCommand"/> does and
/// when it can be done. The key handler used to be that place, which meant a binding could not be
/// changed without moving the body it ran, and nothing outside the key handler could invoke an
/// editor action by name.
/// </summary>
public partial class CodeDisplay
{
    /// <summary>
    /// <see cref="CanExecute"/> is the guard: it decides whether a key is claimed, so tightening it lets
    /// the key bubble to ancestors. <see cref="HasEffect"/> narrows only what a menu is told — Undo with
    /// an empty stack still claims Ctrl+Z, but a menu greys the row because running it changes nothing.
    /// </summary>
    private readonly record struct CommandEntry(
        Func<CodeDisplay, bool> CanExecute,
        Action<CodeDisplay> Execute,
        Func<CodeDisplay, bool>? HasEffect = null
    );

    /// <summary>Available whenever the editor is editable; the guard every edit shares.</summary>
    private static readonly Func<CodeDisplay, bool> Editable = static e => !e.ReadOnly;

    /// <summary>Available always — reading, navigating and looking things up work read-only too,
    /// which matters because this app opens a file read-only whenever it cannot reproduce it.</summary>
    private static readonly Func<CodeDisplay, bool> Always = static _ => true;

    /// <summary>
    /// Run a command by name. False means the command has no implementation here or its guard
    /// refused — a read-only editor asked to cut, a Dismiss with nothing to dismiss — and the caller
    /// is free to let the key bubble.
    /// </summary>
    public bool ExecuteCommand(CodeEditorCommand command)
    {
        if (!Commands.TryGetValue(command, out var entry) || !entry.CanExecute(this))
            return false;

        entry.Execute(this);
        return true;
    }

    /// <summary>Whether <see cref="ExecuteCommand"/> would do something. What a menu item, a toolbar
    /// button or a settings page asks before offering the command. Stricter than ExecuteCommand's own
    /// guard for Undo, Redo and Paste: with nothing to undo, redo or paste they still run (and claim
    /// their key) but answer false here.</summary>
    public bool CanExecuteCommand(CodeEditorCommand command) =>
        Commands.TryGetValue(command, out var entry) && entry.CanExecute(this) && (entry.HasEffect?.Invoke(this) ?? true);

    /// <summary>The commands this control implements. A member of the enum that is absent is
    /// bindable but not yet runnable; the keymap keeps it, and asking to run it answers false.</summary>
    internal static IReadOnlyCollection<CodeEditorCommand> ImplementedCommands => Commands.Keys;

    private static readonly Dictionary<CodeEditorCommand, CommandEntry> Commands = new()
    {
        [CodeEditorCommand.ShowSignatureHelp] = new(Always, static e => e.ShowSignatureHelp()),
        [CodeEditorCommand.ShowHoverAtCaret] = new(Always, static e => e.ShowHoverAtCaret()),
        [CodeEditorCommand.ShowGoToSymbol] = new(Always, static e => e.RequestGoToSymbol()),
        [CodeEditorCommand.GoToDefinition] = new(Always, static e => e.GoToDefinition()),
        [CodeEditorCommand.NextDiagnostic] = new(Always, static e => e.NextDiagnostic()),
        [CodeEditorCommand.PreviousDiagnostic] = new(Always, static e => e.PreviousDiagnostic()),
        [CodeEditorCommand.NextChange] = new(Always, static e => e.NextChange()),
        [CodeEditorCommand.PreviousChange] = new(Always, static e => e.PreviousChange()),
        [CodeEditorCommand.TriggerCompletion] = new(Editable, static e => e.TriggerCompletion()),
        [CodeEditorCommand.ShowCodeActions] = new(Editable, static e => e.ShowCodeActions()),

        // Bookmarks are navigation, not editing: a read-only file is exactly where a reader wants
        // them, so none of the four is gated on being editable.
        [CodeEditorCommand.ToggleBookmark] = new(Always, static e => e.ToggleBookmark()),
        [CodeEditorCommand.NextBookmark] = new(Always, static e => e.NextBookmark()),
        [CodeEditorCommand.PreviousBookmark] = new(Always, static e => e.PreviousBookmark()),
        [CodeEditorCommand.ClearBookmarks] = new(Always, static e => e.ClearBookmarks()),

        [CodeEditorCommand.BeginRename] = new(Editable, static e => e.BeginRename()),
        [CodeEditorCommand.Copy] = new(Always, static e => e.CopyForCommand()),
        [CodeEditorCommand.Cut] = new(Editable, static e => e.Cut()),
        // Cut and Copy have no HasEffect: with nothing selected they act on the line or the document.
        [CodeEditorCommand.Paste] = new(Editable, static e => e.Paste(), static e => e.ClipboardHasText()),
        [CodeEditorCommand.Undo] = new(Editable, static e => e.Undo(), static e => e.CanUndo),
        [CodeEditorCommand.Redo] = new(Editable, static e => e.Redo(), static e => e.CanRedo),
        [CodeEditorCommand.SelectAll] = new(Always, static e => e.SelectAll()),
        [CodeEditorCommand.ZoomIn] = new(Always, static e => e.ZoomIn()),
        [CodeEditorCommand.ZoomOut] = new(Always, static e => e.ZoomOut()),
        [CodeEditorCommand.ResetZoom] = new(Always, static e => e.ResetZoom()),
        [CodeEditorCommand.ToggleWordWrap] = new(Always, static e => e.WordWrap = !e.WordWrap),
        [CodeEditorCommand.ToggleLineComment] = new(Editable, static e => e.ToggleLineComment()),
        [CodeEditorCommand.ToggleBlockComment] = new(Editable, static e => e.ToggleBlockComment()),

        [CodeEditorCommand.Find] = new(Always, static e => e.RequestFind()),
        [CodeEditorCommand.Replace] = new(Editable, static e => e.RequestReplace()),
        [CodeEditorCommand.GoToLine] = new(Always, static e => e.GoToLineRequested?.Invoke()),
        [CodeEditorCommand.AddNextOccurrence] = new(Editable, static e => e.AddNextOccurrence()),
        [CodeEditorCommand.SelectAllOccurrences] = new(Editable, static e => e.SelectAllOccurrences()),
        [CodeEditorCommand.SelectCurrentLine] = new(Always, static e => e.SelectCurrentLine()),

        // Stepping matches only means anything once a search has found some. The key handler's own
        // guard, kept as the command's, so a menu item cannot offer a step that does nothing.
        [CodeEditorCommand.FindNext] = new(static e => e._matches.Count > 0, static e => e.FindNext()),
        [CodeEditorCommand.FindPrevious] = new(static e => e._matches.Count > 0, static e => e.FindPrevious()),

        [CodeEditorCommand.Dismiss] = new(static e => e.HasSomethingToDismiss, static e => e.DismissTopmost()),

        [CodeEditorCommand.JumpToMatchingBracket] = new(Always, static e => e.JumpToMatchingBracket()),
        [CodeEditorCommand.SelectToMatchingBracket] = new(Always, static e => e.SelectToMatchingBracket()),
        [CodeEditorCommand.Indent] = new(Editable, static e => e.Indent()),
        [CodeEditorCommand.Outdent] = new(Editable, static e => e.Outdent()),
        [CodeEditorCommand.DeleteWordBackward] = new(Editable, static e => e.DeleteWord(forward: false)),
        [CodeEditorCommand.DeleteWordForward] = new(Editable, static e => e.DeleteWord(forward: true)),
        [CodeEditorCommand.InsertLineAbove] = new(Editable, static e => e.InsertLineAbove()),
        [CodeEditorCommand.InsertLineBelow] = new(Editable, static e => e.InsertLineBelow()),
        [CodeEditorCommand.TransposeChars] = new(Editable, static e => e.TransposeChars()),
        [CodeEditorCommand.AddCaretAbove] = new(Editable, static e => e.AddCaretAbove()),
        [CodeEditorCommand.AddCaretBelow] = new(Editable, static e => e.AddCaretBelow()),
        [CodeEditorCommand.MoveLineUp] = new(Editable, static e => e.MoveLines(down: false)),
        [CodeEditorCommand.MoveLineDown] = new(Editable, static e => e.MoveLines(down: true)),
        [CodeEditorCommand.DuplicateLinesAbove] = new(Editable, static e => e.DuplicateLines(below: false)),
        [CodeEditorCommand.DuplicateLinesBelow] = new(Editable, static e => e.DuplicateLines(below: true)),
        [CodeEditorCommand.DeleteLines] = new(Editable, static e => e.DeleteLines()),
        [CodeEditorCommand.JoinLines] = new(Editable, static e => e.JoinLines()),
        [CodeEditorCommand.ExpandSelection] = new(Always, static e => e.ExpandSelection()),
        [CodeEditorCommand.ShrinkSelection] = new(Always, static e => e.ShrinkSelection()),

        [CodeEditorCommand.ToggleFold] = new(Always, static e => e.ToggleFold()),
        [CodeEditorCommand.FoldAll] = new(Always, static e => e.FoldAll()),
        [CodeEditorCommand.UnfoldAll] = new(Always, static e => e.UnfoldAll()),
        [CodeEditorCommand.ToggleAllFolds] = new(Always, static e => e.ToggleAllFolds()),
        [CodeEditorCommand.CommentSelection] = new(Editable, static e => e.CommentSelection()),
        [CodeEditorCommand.UncommentSelection] = new(Editable, static e => e.UncommentSelection()),
        [CodeEditorCommand.DuplicateLine] = new(Editable, static e => e.DuplicateLine()),
        [CodeEditorCommand.CutLine] = new(Editable, static e => e.CutLine()),
        [CodeEditorCommand.MakeUppercase] = new(Editable, static e => e.TransformCase(LetterCase.Upper)),
        [CodeEditorCommand.MakeLowercase] = new(Editable, static e => e.TransformCase(LetterCase.Lower)),
        [CodeEditorCommand.TrimTrailingWhitespace] = new(Editable, static e => e.TrimTrailingWhitespace()),
    };

    /// <summary>Whether a chord claims a command, given the modifier state and the editor's own
    /// state. The editor is a parameter rather than a capture so the table can stay static.</summary>
    internal delegate bool LegacyMatch(CodeDisplay editor, int keyCode, bool ctrl, bool shift, bool alt);

    private readonly record struct LegacyBinding(LegacyMatch Matches, CodeEditorCommand Command);

    /// <summary>
    /// The bindings this editor shipped with, as the key handler expressed them: IN ORDER, and with
    /// the same broad modifier tests. "Ctrl+C" here means what it has always meant — Ctrl is down,
    /// and nothing is said about Shift or Alt — so Ctrl+Shift+C still copies, as it did before there
    /// was a keymap. Reading them as exact chords would be a silent behaviour change for every
    /// modified press a user has in their fingers, which is why the preset that DOES use exact
    /// chords is a separate one rather than a reinterpretation of this one.
    /// <para>
    /// Order is meaning: Ctrl+F2 must be tried before plain F2, and Ctrl+Alt+Up before Alt+Up, or the
    /// broader binding swallows the narrower one.
    /// </para>
    /// <para>
    /// A Ctrl+Alt press the active layout types a character for is AltGr text and skips this table.
    /// </para>
    /// </summary>
    private static readonly LegacyBinding[] LegacyBindings =
    [
        new(static (_, k, c, s, _) => k == 0x20 && c && s, CodeEditorCommand.ShowSignatureHelp),
        new(static (_, k, c, s, _) => k == 0x4F && c && s, CodeEditorCommand.ShowGoToSymbol),
        new(static (_, k, _, s, _) => k == 0x77 && s, CodeEditorCommand.PreviousDiagnostic),
        new(static (_, k, _, _, _) => k == 0x77, CodeEditorCommand.NextDiagnostic),
        new(static (_, k, _, s, a) => k == 0x74 && a && s, CodeEditorCommand.PreviousChange),
        new(static (_, k, _, _, a) => k == 0x74 && a, CodeEditorCommand.NextChange),
        new(static (e, k, c, _, _) => k == 0x20 && c && !e.ReadOnly, CodeEditorCommand.TriggerCompletion),
        new(static (e, k, c, _, _) => k == 0xBE && c && !e.ReadOnly, CodeEditorCommand.ShowCodeActions),
        // Bookmarks share F2 with rename, so the modified chords are tried first and plain F2 still
        // reaches rename exactly as it did.
        new(static (_, k, c, s, a) => k == 0x71 && c && !s && !a, CodeEditorCommand.ToggleBookmark),
        new(static (_, k, c, s, a) => k == 0x71 && a && !c && !s, CodeEditorCommand.NextBookmark),
        new(static (_, k, c, s, a) => k == 0x71 && s && !c && !a, CodeEditorCommand.PreviousBookmark),
        new(static (e, k, _, _, _) => k == 0x71 && !e.ReadOnly, CodeEditorCommand.BeginRename),
        new(static (_, k, c, _, _) => k == 0x43 && c, CodeEditorCommand.Copy),
        new(static (e, k, c, _, _) => k == 0x58 && c && !e.ReadOnly, CodeEditorCommand.Cut),
        new(static (e, k, c, _, _) => k == 0x56 && c && !e.ReadOnly, CodeEditorCommand.Paste),
        new(static (e, k, c, s, _) => k == 0x5A && c && !e.ReadOnly && !s, CodeEditorCommand.Undo),
        new(static (e, k, c, _, _) => k == 0x59 && c && !e.ReadOnly, CodeEditorCommand.Redo),
        new(static (e, k, c, s, _) => k == 0x5A && c && !e.ReadOnly && s, CodeEditorCommand.Redo),
        new(static (_, k, c, _, _) => k == 0x41 && c, CodeEditorCommand.SelectAll),
        new(static (_, k, _, _, a) => k == 0x5A && a, CodeEditorCommand.ToggleWordWrap),
        new(static (e, k, c, _, _) => k == 0xBF && c && !e.ReadOnly, CodeEditorCommand.ToggleLineComment),
        new(static (e, k, _, s, a) => k == 0x41 && a && s && !e.ReadOnly, CodeEditorCommand.ToggleBlockComment),
        new(static (_, k, c, _, _) => k == 0x46 && c, CodeEditorCommand.Find),
        new(static (e, k, c, _, _) => k == 0x48 && c && !e.ReadOnly, CodeEditorCommand.Replace),
        new(static (_, k, c, _, _) => k == 0x47 && c, CodeEditorCommand.GoToLine),
        new(static (e, k, c, _, _) => k == 0x44 && c && !e.ReadOnly, CodeEditorCommand.AddNextOccurrence),
        new(static (e, k, c, s, _) => k == 0x4C && c && s && !e.ReadOnly, CodeEditorCommand.SelectAllOccurrences),
        new(static (_, k, c, s, _) => k == 0x4C && c && !s, CodeEditorCommand.SelectCurrentLine),
        new(static (e, k, _, s, _) => k == 0x72 && s && e._matches.Count > 0, CodeEditorCommand.FindPrevious),
        new(static (e, k, _, _, _) => k == 0x72 && e._matches.Count > 0, CodeEditorCommand.FindNext),
        new(static (e, k, _, _, _) => k == 0x1B && e.HasSomethingToDismiss, CodeEditorCommand.Dismiss),
        new(static (_, k, c, s, _) => k == 0xDD && c && s, CodeEditorCommand.SelectToMatchingBracket),
        new(static (_, k, c, _, _) => k == 0xDD && c, CodeEditorCommand.JumpToMatchingBracket),
        new(static (e, k, _, s, _) => k == 0x09 && s && !e.ReadOnly, CodeEditorCommand.Outdent),
        new(static (e, k, _, _, _) => k == 0x09 && !e.ReadOnly, CodeEditorCommand.Indent),
        // Only the Ctrl halves of Backspace and Delete are commands; the plain presses are text
        // input and stay on the editing path with the rest of it.
        new(static (e, k, c, _, _) => k == 0x08 && c && !e.ReadOnly, CodeEditorCommand.DeleteWordBackward),
        new(static (e, k, c, _, _) => k == 0x2E && c && !e.ReadOnly, CodeEditorCommand.DeleteWordForward),
        new(static (e, k, c, s, _) => k == 0x0D && c && s && !e.ReadOnly, CodeEditorCommand.InsertLineAbove),
        new(static (e, k, c, _, _) => k == 0x0D && c && !e.ReadOnly, CodeEditorCommand.InsertLineBelow),
        new(static (e, k, c, _, _) => k == 0x54 && c && !e.ReadOnly, CodeEditorCommand.TransposeChars),
        new(static (e, k, c, _, a) => k == 0x26 && c && a && !e.ReadOnly, CodeEditorCommand.AddCaretAbove),
        new(static (e, k, c, _, a) => k == 0x28 && c && a && !e.ReadOnly, CodeEditorCommand.AddCaretBelow),
        new(static (e, k, _, s, a) => k == 0x26 && a && s && !e.ReadOnly, CodeEditorCommand.DuplicateLinesAbove),
        new(static (e, k, _, _, a) => k == 0x26 && a && !e.ReadOnly, CodeEditorCommand.MoveLineUp),
        new(static (e, k, _, s, a) => k == 0x28 && a && s && !e.ReadOnly, CodeEditorCommand.DuplicateLinesBelow),
        new(static (e, k, _, _, a) => k == 0x28 && a && !e.ReadOnly, CodeEditorCommand.MoveLineDown),
        new(static (e, k, c, s, _) => k == 0x4B && c && s && !e.ReadOnly, CodeEditorCommand.DeleteLines),
        new(static (e, k, c, _, _) => k == 0x4A && c && !e.ReadOnly, CodeEditorCommand.JoinLines),
        new(static (_, k, _, s, a) => k == 0x27 && a && s, CodeEditorCommand.ExpandSelection),
        new(static (_, k, _, s, a) => k == 0x25 && a && s, CodeEditorCommand.ShrinkSelection),
        // Exact, unlike the rows above: no one's fingers learned a modified F12 from this editor, and
        // Ctrl/Shift/Alt+F12 stay free for the peek and references commands other editors put there.
        new(static (_, k, c, s, a) => k == 0x7B && !c && !s && !a, CodeEditorCommand.GoToDefinition),
    ];

    /// <summary>
    /// Try the shipped bindings in order. A match CLAIMS the key whether or not the command then
    /// does anything, which is what the switch's <c>return true</c> meant: a chord this editor
    /// recognises must not also reach an ancestor.
    /// </summary>
    private bool TryHandleLegacyBinding(int keyCode, bool ctrl, bool shift, bool alt)
    {
        // Another preset is a different keymap, not this one with additions: its exact chords are the
        // whole of it, and a command it leaves unbound stays unbound.
        if (Preset != CodeEditorPreset.Current)
            return false;

        if (ctrl && alt && TypedCharResolver.AltGrTypes(keyCode, shift, KeyboardLayout()))
            return false;

        foreach (var binding in LegacyBindings)
        {
            // A command the user has reassigned must not still answer to the chord it used to have.
            if (_overriddenCommands.Contains(binding.Command))
                continue;

            if (!binding.Matches(this, keyCode, ctrl, shift, alt))
                continue;

            ExecuteCommand(binding.Command);
            return true;
        }

        return false;
    }

    /// <summary>The shipped bindings, for a gate that has to prove the preset it builds from them
    /// says the same thing.</summary>
    internal static IReadOnlyList<(CodeEditorCommand Command, LegacyMatch Matches)> LegacyBindingsForTest =>
        [.. LegacyBindings.Select(static b => (b.Command, b.Matches))];

    /// <summary>Run the legacy layer headlessly, for a characterization test that must drive the
    /// same ordered table the key handler drives.</summary>
    internal bool TryHandleLegacyBindingForTest(int keyCode, bool ctrl, bool shift, bool alt) =>
        TryHandleLegacyBinding(keyCode, ctrl, shift, alt);

    /// <summary>
    /// Copy's policy, which the preset owns rather than the binding. A selection is copied unchanged
    /// in every preset; with nothing selected this editor's own behaviour copies the whole document
    /// — the read-only code panels it ships in are usually a whole thing worth copying — while
    /// Visual Studio copies the caret's line, terminator and all. Applying a preset changes this
    /// together with its chords.
    /// </summary>
    private void CopyForCommand()
    {
        if (_hasSelection || Preset != CodeEditorPreset.VisualStudio2022)
        {
            CopySelectionOrAll();
            return;
        }

        ClipboardSet(_document.GetLine(_caretLine) + "\n");
    }

    /// <summary>Find's replace half, which is a request plus the built-in bar's replace row when the
    /// host has not opted out of that bar.</summary>
    private void RequestReplace()
    {
        ReplaceRequested?.Invoke();
        if (UseBuiltInFindBar)
            ShowReplaceBar();
    }

    /// <summary>Whether anything is open that Escape would close.</summary>
    private bool HasSomethingToDismiss => _signatureActive || HasMultipleCarets || IsFindBarVisible || _searchQuery.Length > 0;

    /// <summary>
    /// Close the innermost thing that is open, in the order the key handler has always tried them:
    /// signature help, then a multi-caret selection, then the find bar, then a search left active
    /// with no bar. One press closes one thing, which is what makes repeated Escape work through the
    /// layers rather than clearing them all at once.
    /// </summary>
    private void DismissTopmost()
    {
        if (_signatureActive)
        {
            DismissSignature();
            return;
        }

        if (HasMultipleCarets)
        {
            CollapseCarets();
            return;
        }

        if (IsFindBarVisible)
        {
            CloseFindBar();
            return;
        }

        if (_searchQuery.Length > 0)
            ClearSearch();
    }
}
