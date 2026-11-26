namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The command registry, and the shipped bindings that reach it. Two separate claims: every command
/// in the registry DOES something observable — a document, caret, selection, panel or event moves,
/// never merely a true return value — and the chords this editor shipped with still reach the same
/// commands, in the same order, with the same broad modifier tests they always had.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayCommandDispatchTests
{
    public CodeDisplayCommandDispatchTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private const string Sample = "alpha beta (one)\ngamma delta\nepsilon zeta   \nlast line";

    /// <summary>An editor plus the things a command can be observed through that the control itself
    /// does not keep: what reached the clipboard, and which request events fired.</summary>
    private sealed class Probe
    {
        public Probe(bool readOnly = false, string code = Sample)
        {
            Editor = new CodeDisplay
            {
                Code = code,
                Width = 600,
                Height = 400,
                ReadOnly = readOnly,
                UseBuiltInFindBar = false,
            };
            Editor.ClipboardSet = text =>
            {
                Clipboard = text;
                return true;
            };
            Editor.ClipboardGet = () => Clipboard;
            Editor.ClipboardHasText = () => Clipboard.Length > 0;
            Editor.FindRequested += () => Events.Add("find");
            Editor.ReplaceRequested += () => Events.Add("replace");
            Editor.GoToLineRequested += () => Events.Add("goto");
        }

        public CodeDisplay Editor { get; }

        public string Clipboard { get; private set; } = "";

        public List<string> Events { get; } = [];

        /// <summary>A number the prepare step leaves for its own observation, when what the command
        /// does is best said as "less than it was".</summary>
        public int Mark { get; set; }
    }

    private sealed class AnySignature : ISignatureHelpProvider
    {
        public SignatureHelp? GetSignatureHelp(SignatureHelpContext c) =>
            new() { Label = c.FunctionName + "(int a)", Parameters = [new SignatureParameter { Label = "int a" }] };
    }

    private sealed class OneAction : ICodeActionProvider
    {
        public IEnumerable<CodeAction> GetCodeActions(CodeActionContext c)
        {
            if (c.Diagnostics.Count == 0)
                yield break;
            yield return new CodeAction { Title = "Fix", Kind = CodeActionKind.QuickFix };
        }
    }

    private static Diagnostic Problem(int line) =>
        new()
        {
            Line = line,
            StartColumn = 0,
            EndColumn = 3,
            Severity = DiagnosticSeverity.Error,
            Message = "boom",
        };

    // ── Every registry entry, one observable each ──

    /// <summary>
    /// How to make each command applicable, and what to look at afterwards. A command missing from
    /// here fails the coverage check below, so the registry cannot gain an entry nothing watches.
    /// </summary>
    private static readonly Dictionary<CodeEditorCommand, (Action<Probe> Prepare, Func<Probe, bool> Observed)> Expectations =
        new()
        {
            [CodeEditorCommand.ShowSignatureHelp] = (
                static p =>
                {
                    p.Editor.Code = "M(";
                    p.Editor.AddSignatureHelpProvider(new AnySignature());
                    End(p);
                },
                static p => p.Editor.DebugSignatureActive
            ),
            [CodeEditorCommand.ShowHoverAtCaret] = (
                static p =>
                {
                    p.Editor.SetDiagnostics([Problem(0)]);
                    p.Editor.SetCaretForTest(0, 1);
                },
                static p => p.Editor.DebugHoverActive
            ),
            [CodeEditorCommand.ShowGoToSymbol] = (Symbols, static p => p.Editor.DebugSymbolPickerActive),
            [CodeEditorCommand.NextDiagnostic] = (Diagnose, static p => p.Editor.CaretLine == 2),
            [CodeEditorCommand.PreviousDiagnostic] = (Diagnose, static p => p.Editor.CaretLine == 2),
            [CodeEditorCommand.NextChange] = (Changed, static p => p.Editor.CaretLine == 1),
            [CodeEditorCommand.PreviousChange] = (Changed, static p => p.Editor.CaretLine == 1),
            [CodeEditorCommand.TriggerCompletion] = (
                static p =>
                {
                    p.Editor.Code = "alphabet\nalp";
                    Caret(p, 1);
                    End(p);
                },
                static p => p.Editor.IsCompletionActive
            ),
            [CodeEditorCommand.ShowCodeActions] = (
                static p =>
                {
                    p.Editor.AddCodeActionProvider(new OneAction());
                    p.Editor.SetDiagnostics([Problem(0)]);
                },
                static p => p.Editor.DebugCodeActionMenuActive
            ),
            [CodeEditorCommand.ToggleBookmark] = (static _ => { }, static p => p.Editor.Bookmarks.Count == 1),
            [CodeEditorCommand.NextBookmark] = (Bookmarked, static p => p.Editor.CaretLine == 2),
            [CodeEditorCommand.PreviousBookmark] = (Bookmarked, static p => p.Editor.CaretLine == 2),
            [CodeEditorCommand.ClearBookmarks] = (Bookmarked, static p => p.Editor.Bookmarks.Count == 0),
            [CodeEditorCommand.BeginRename] = (static _ => { }, static p => p.Editor.DebugRenameActive),
            [CodeEditorCommand.Copy] = (static _ => { }, static p => p.Clipboard == Sample),
            [CodeEditorCommand.Cut] = (
                static _ => { },
                static p =>
                    p.Clipboard.StartsWith("alpha", StringComparison.Ordinal)
                    && !p.Editor.Code.StartsWith("alpha", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.Paste] = (
                static p =>
                {
                    p.Editor.SelectAll();
                    p.Editor.Cut(); // fills the probe's clipboard and empties the document
                },
                static p => p.Editor.Code.StartsWith("alpha", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.Undo] = (Typed, static p => p.Editor.Code == Sample),
            [CodeEditorCommand.Redo] = (
                static p =>
                {
                    Typed(p);
                    p.Editor.Undo();
                },
                static p => p.Editor.Code != Sample
            ),
            [CodeEditorCommand.SelectAll] = (static _ => { }, static p => p.Editor.SelectionLength == Sample.Length),
            [CodeEditorCommand.ZoomIn] = (static _ => { }, static p => p.Editor.FontSize > 12f),
            [CodeEditorCommand.ZoomOut] = (static p => p.Editor.FontSize = 20f, static p => p.Editor.FontSize < 20f),
            [CodeEditorCommand.ResetZoom] = (
                static p => p.Editor.FontSize = 22f,
                static p => Math.Abs(p.Editor.FontSize - 22f) > 0.01f
            ),
            [CodeEditorCommand.ToggleWordWrap] = (static _ => { }, static p => p.Editor.WordWrap),
            [CodeEditorCommand.ToggleLineComment] = (
                CSharp,
                static p => p.Editor.Code.StartsWith("//", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.ToggleBlockComment] = (
                static p =>
                {
                    CSharp(p);
                    SelectWord(p);
                },
                static p => p.Editor.Code.Contains("/*", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.Find] = (static _ => { }, static p => p.Events.Contains("find")),
            [CodeEditorCommand.Replace] = (static _ => { }, static p => p.Events.Contains("replace")),
            [CodeEditorCommand.GoToLine] = (static _ => { }, static p => p.Events.Contains("goto")),
            [CodeEditorCommand.AddNextOccurrence] = (static _ => { }, static p => p.Editor.SelectionLength > 0),
            [CodeEditorCommand.SelectAllOccurrences] = (
                static p =>
                {
                    p.Editor.Code = "one\none";
                    Select(p, 3); // exactly "one" — a selection that crossed the newline would match nothing
                },
                static p => p.Editor.CaretCount > 1
            ),
            [CodeEditorCommand.SelectCurrentLine] = (static _ => { }, static p => p.Editor.SelectionLength > 0),
            [CodeEditorCommand.FindNext] = (Searched, static p => p.Editor.CaretLine == 2),
            [CodeEditorCommand.FindPrevious] = (Searched, static p => p.Editor.CaretLine == 2),
            [CodeEditorCommand.Dismiss] = (Searched, static p => p.Editor.SearchQuery.Length == 0),
            [CodeEditorCommand.JumpToMatchingBracket] = (OnBracket, static p => p.Editor.CaretColumn != 15),
            [CodeEditorCommand.SelectToMatchingBracket] = (OnBracket, static p => p.Editor.SelectionLength > 0),
            [CodeEditorCommand.Indent] = (
                static _ => { },
                static p => p.Editor.Code.StartsWith("    alpha", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.Outdent] = (
                static p => p.Editor.Code = "    alpha",
                static p => p.Editor.Code.StartsWith("alpha", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.DeleteWordBackward] = (
                static p =>
                {
                    Caret(p, 1);
                    End(p);
                },
                static p => !p.Editor.Code.Contains("delta", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.DeleteWordForward] = (
                static _ => { },
                static p => !p.Editor.Code.StartsWith("alpha", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.InsertLineAbove] = (static _ => { }, static p => p.Editor.Code.StartsWith('\n')),
            [CodeEditorCommand.InsertLineBelow] = (static _ => { }, static p => p.Editor.CaretLine == 1),
            [CodeEditorCommand.TransposeChars] = (
                static p =>
                {
                    p.Editor.HandleKey(Right, ctrl: false, shift: false);
                    p.Editor.HandleKey(Right, ctrl: false, shift: false);
                },
                static p =>
                    p.Editor.Code.StartsWith("apl", StringComparison.Ordinal)
                    || p.Editor.Code.StartsWith("laph", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.AddCaretAbove] = (static p => Caret(p, 2), static p => p.Editor.CaretCount == 2),
            [CodeEditorCommand.AddCaretBelow] = (static _ => { }, static p => p.Editor.CaretCount == 2),
            [CodeEditorCommand.MoveLineUp] = (
                static p => Caret(p, 1),
                static p => p.Editor.Code.StartsWith("gamma", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.MoveLineDown] = (
                static _ => { },
                static p => p.Editor.Code.StartsWith("gamma", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.DuplicateLinesAbove] = (
                static _ => { },
                static p => p.Editor.Code.StartsWith("alpha beta (one)\nalpha beta (one)", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.DuplicateLinesBelow] = (
                static _ => { },
                static p => p.Editor.Code.StartsWith("alpha beta (one)\nalpha beta (one)", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.DeleteLines] = (
                static _ => { },
                static p => p.Editor.Code.StartsWith("gamma", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.JoinLines] = (
                static _ => { },
                static p => p.Editor.Code.StartsWith("alpha beta (one) gamma", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.ExpandSelection] = (static _ => { }, static p => p.Editor.SelectionLength > 0),
            // Shrink walks back down the stack Expand built, so the fixture has to have expanded first.
            [CodeEditorCommand.ShrinkSelection] = (
                static p =>
                {
                    p.Editor.ExpandSelection();
                    p.Editor.ExpandSelection();
                    p.Mark = p.Editor.SelectionLength;
                },
                static p => p.Editor.SelectionLength < p.Mark
            ),
            [CodeEditorCommand.CommentSelection] = (CSharp, static p => p.Editor.Code.StartsWith("//", StringComparison.Ordinal)),
            [CodeEditorCommand.UncommentSelection] = (
                static p =>
                {
                    CSharp(p);
                    p.Editor.ToggleLineComment(); // something to uncomment
                },
                static p => !p.Editor.Code.StartsWith("//", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.DuplicateLine] = (
                static _ => { },
                static p => p.Editor.Code.StartsWith("alpha beta (one)\nalpha beta (one)", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.CutLine] = (
                static _ => { },
                static p => p.Clipboard == "alpha beta (one)\n" && p.Editor.Code.StartsWith("gamma", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.ToggleFold] = (Foldable, static p => p.Editor.IsFolded(0)),
            [CodeEditorCommand.ToggleAllFolds] = (Foldable, static p => p.Editor.IsFolded(0)),
            [CodeEditorCommand.FoldAll] = (Foldable, static p => p.Editor.IsFolded(0)),
            [CodeEditorCommand.UnfoldAll] = (
                static p =>
                {
                    Foldable(p);
                    p.Editor.FoldAll();
                },
                static p => !p.Editor.IsFolded(0)
            ),
            [CodeEditorCommand.MakeUppercase] = (
                SelectWord,
                static p => p.Editor.Code.StartsWith("ALPHA", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.MakeLowercase] = (
                static p =>
                {
                    p.Editor.Code = "ALPHA beta";
                    SelectWord(p);
                },
                static p => p.Editor.Code.StartsWith("alpha", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.TrimTrailingWhitespace] = (
                static _ => { },
                static p => !p.Editor.Code.Contains("zeta   ", StringComparison.Ordinal)
            ),
            [CodeEditorCommand.GoToDefinition] = (
                static p => p.Editor.DefinitionMissed += m => p.Events.Add("missed:" + m),
                static p => p.Events.Contains("missed:No definition found")
            ),
        };

    private const int Right = 0x27,
        End_ = 0x23,
        Delete = 0x2E,
        Escape = 0x1B,
        Tab = 0x09,
        F1 = 0x70,
        F2 = 0x71,
        F3 = 0x72,
        Up = 0x26,
        Down = 0x28,
        Space = 0x20,
        F12 = 0x7B;

    private static void End(Probe p) => p.Editor.HandleKey(End_, ctrl: false, shift: false);

    private static void Typed(Probe p) => p.Editor.HandleKey(Delete, ctrl: false, shift: false);

    private static void Diagnose(Probe p) => p.Editor.SetDiagnostics([Problem(2)]);

    private static void Changed(Probe p) =>
        p.Editor.SetBaseline("alpha beta (one)\nWAS SOMETHING ELSE\nepsilon zeta   \nlast line");

    private static void Bookmarked(Probe p)
    {
        Caret(p, 2);
        p.Editor.ToggleBookmark();
        Caret(p, 0);
    }

    /// <summary>Move the caret to a line by INDEX, by walking from the top. GoToLine takes the number
    /// a reader sees, which is one more, and a fixture that mixes the two quietly tests the wrong
    /// line.</summary>
    private static void Caret(Probe p, int lineIndex)
    {
        p.Editor.HandleKey(0x24, ctrl: true, shift: false); // Ctrl+Home
        for (int i = 0; i < lineIndex; i++)
            p.Editor.HandleKey(Down, ctrl: false, shift: false);
    }

    private static void Searched(Probe p) => p.Editor.Find("epsilon");

    private static void OnBracket(Probe p) => p.Editor.HandleKey(End_, ctrl: false, shift: false); // end of line 0, just past ')'

    private static void CSharp(Probe p) => p.Editor.Language = CodeLanguage.CSharp;

    private static void Symbols(Probe p)
    {
        p.Editor.Language = CodeLanguage.CSharp;
        p.Editor.Code = "class C\n{\n    void M() { }\n}";
    }

    private static void SelectWord(Probe p) => Select(p, 5);

    private static void Select(Probe p, int characters)
    {
        for (int i = 0; i < characters; i++)
            p.Editor.HandleKey(Right, ctrl: false, shift: true);
    }

    /// <summary>A region foldable at LINE 0. Folding here is indentation-based, so the brace on its
    /// own line would make line 1 the region head and leave line 0 unfoldable.</summary>
    private static void Foldable(Probe p) => p.Editor.Code = "void M() {\n    body();\n    more();\n}\ntail";

    [Fact]
    public void EveryImplementedCommand_IsWatchedHere()
    {
        Assert.All(CodeDisplay.ImplementedCommands, c => Assert.True(Expectations.ContainsKey(c)));
    }

    /// <summary>Every command the enum names now has a body. Stated so the list cannot drift into
    /// "some commands quietly do nothing" — a member added without a registry entry fails here.</summary>
    [Fact]
    public void EveryCommandIsImplemented()
    {
        var missing = Enum.GetValues<CodeEditorCommand>()
            .Except(CodeDisplay.ImplementedCommands)
            .OrderBy(c => c.ToString(), StringComparer.Ordinal)
            .ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void EveryImplementedCommand_ChangesSomethingObservable()
    {
        foreach (var command in CodeDisplay.ImplementedCommands)
        {
            var probe = new Probe();
            var (prepare, observed) = Expectations[command];
            prepare(probe);

            Assert.True(probe.Editor.ExecuteCommand(command), $"{command} refused to run.");
            Assert.True(observed(probe), $"{command} ran but changed nothing observable.");
        }
    }

    [Fact]
    public void EveryEditingCommand_IsRefusedByAReadOnlyEditor()
    {
        foreach (var command in CodeDisplay.ImplementedCommands)
        {
            var locked = new Probe(readOnly: true);
            if (!locked.Editor.CanExecuteCommand(command))
                Assert.False(locked.Editor.ExecuteCommand(command), $"{command} ran on a read-only editor.");
        }
    }

    [Fact]
    public void ReadOnly_RefusesTheEditsAndKeepsTheReading()
    {
        var locked = new Probe(readOnly: true).Editor;
        foreach (
            var edit in new[]
            {
                CodeEditorCommand.Cut,
                CodeEditorCommand.Paste,
                CodeEditorCommand.Undo,
                CodeEditorCommand.Indent,
                CodeEditorCommand.DeleteLines,
            }
        )
            Assert.False(locked.CanExecuteCommand(edit));

        // Reading, navigating and bookmarking are what a read-only file is for.
        foreach (
            var reading in new[]
            {
                CodeEditorCommand.Copy,
                CodeEditorCommand.SelectAll,
                CodeEditorCommand.ToggleBookmark,
                CodeEditorCommand.NextBookmark,
                CodeEditorCommand.Find,
                CodeEditorCommand.ZoomIn,
            }
        )
            Assert.True(locked.CanExecuteCommand(reading));
    }

    /// <summary>
    /// Every member now has a body, so the registry-miss path has no member left to demonstrate it —
    /// but the path still has to hold, because a stored keymap can name a command this build does not
    /// have. It answers false from both questions rather than throwing.
    /// </summary>
    [Fact]
    public void ACommandTheRegistryDoesNotKnow_CannotRunAndSaysSo()
    {
        var editor = new Probe().Editor;
        var unknown = (CodeEditorCommand)9999;

        Assert.False(editor.CanExecuteCommand(unknown));
        Assert.False(editor.ExecuteCommand(unknown));
    }

    [Fact]
    public void UndoRedoAndPaste_AreOfferedOnlyWhenTheyWouldChangeSomething()
    {
        var probe = new Probe();
        var editor = probe.Editor;
        Assert.False(editor.CanExecuteCommand(CodeEditorCommand.Undo));
        Assert.False(editor.CanExecuteCommand(CodeEditorCommand.Redo));
        Assert.False(editor.CanExecuteCommand(CodeEditorCommand.Paste));

        Typed(probe);
        Assert.True(editor.CanExecuteCommand(CodeEditorCommand.Undo));
        Assert.False(editor.CanExecuteCommand(CodeEditorCommand.Redo));

        editor.Undo();
        Assert.True(editor.CanExecuteCommand(CodeEditorCommand.Redo));

        editor.ExecuteCommand(CodeEditorCommand.Copy);
        Assert.True(editor.CanExecuteCommand(CodeEditorCommand.Paste));
    }

    /// <summary>The narrowing is for menus only: the guard that decides whether a key is claimed is
    /// unchanged, so running them with nothing to do still answers true.</summary>
    [Fact]
    public void UndoRedoAndPaste_WithNothingToDo_StillRun()
    {
        var editor = new Probe().Editor;
        Assert.True(editor.ExecuteCommand(CodeEditorCommand.Undo));
        Assert.True(editor.ExecuteCommand(CodeEditorCommand.Redo));
        Assert.True(editor.ExecuteCommand(CodeEditorCommand.Paste));
        Assert.Equal(Sample, editor.Code);
    }

    // ── The shipped bindings, unchanged ──

    /// <summary>
    /// The broad modifier tests, kept deliberately. Ctrl+C has never meant "Ctrl and nothing else"
    /// in this editor, and narrowing it would break every user whose fingers add Shift.
    /// </summary>
    [Theory]
    [InlineData(true, true, false)] // Ctrl+Shift+C
    [InlineData(true, false, true)] // Ctrl+Alt+C
    [InlineData(true, true, true)]
    public void Copy_StillClaimsTheModifiedChords(bool ctrl, bool shift, bool alt)
    {
        var probe = new Probe();
        Assert.True(probe.Editor.HandleKey((int)'C', ctrl, shift, alt));
        Assert.Equal(Sample, probe.Clipboard);
    }

    [Fact]
    public void SignatureHelp_KeepsItsCtrlShiftSpace()
    {
        var probe = new Probe();
        probe.Editor.Code = "M(";
        probe.Editor.AddSignatureHelpProvider(new AnySignature());
        End(probe);
        Assert.True(probe.Editor.HandleKey(Space, ctrl: true, shift: true));
        Assert.True(probe.Editor.DebugSignatureActive);
    }

    /// <summary>F2's four meanings, which are four only because the modified chords are tried
    /// first — read them as one broad F2 and bookmarking renames instead.</summary>
    [Fact]
    public void F2_KeepsItsFourMeanings()
    {
        var bookmark = new Probe().Editor;
        Assert.True(bookmark.HandleKey(F2, ctrl: true, shift: false));
        Assert.Single(bookmark.Bookmarks);
        Assert.False(bookmark.DebugRenameActive);

        var next = new Probe();
        Bookmarked(next);
        Assert.True(next.Editor.HandleKey(F2, ctrl: false, shift: false, alt: true));
        Assert.Equal(2, next.Editor.CaretLine);

        var previous = new Probe();
        Bookmarked(previous);
        Assert.True(previous.Editor.HandleKey(F2, ctrl: false, shift: true));
        Assert.Equal(2, previous.Editor.CaretLine);

        var rename = new Probe().Editor;
        Assert.True(rename.HandleKey(F2, ctrl: false, shift: false));
        Assert.True(rename.DebugRenameActive);
        Assert.Empty(rename.Bookmarks);
    }

    [Fact]
    public void F2_OnAReadOnlyEditor_BookmarksButDoesNotRename()
    {
        var locked = new Probe(readOnly: true).Editor;
        Assert.True(locked.HandleKey(F2, ctrl: true, shift: false));
        Assert.Single(locked.Bookmarks);

        // Rename is an edit, so plain F2 is not claimed at all and bubbles — as it did before there
        // was a registry.
        Assert.False(locked.HandleKey(F2, ctrl: false, shift: false));
        Assert.False(locked.DebugRenameActive);
    }

    /// <summary>The narrower chord is tried first, or the broader one swallows it.</summary>
    [Fact]
    public void CtrlAltUp_AddsACaretRatherThanMovingTheLine()
    {
        var probe = new Probe();
        Caret(probe, 2);
        var editor = probe.Editor;
        Assert.True(editor.HandleKey(Up, ctrl: true, shift: false, alt: true));
        Assert.Equal(2, editor.CaretCount);
        Assert.Equal(Sample, editor.Code);
    }

    [Fact]
    public void ShiftAltUp_DuplicatesRatherThanMoving()
    {
        var editor = new Probe().Editor;
        Assert.True(editor.HandleKey(Up, ctrl: false, shift: true, alt: true));
        Assert.StartsWith("alpha beta (one)\nalpha beta (one)", editor.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void CtrlZ_UndoesAndCtrlShiftZ_Redoes()
    {
        var editor = new Probe().Editor;
        editor.HandleKey(Delete, ctrl: false, shift: false);
        string edited = editor.Code;
        Assert.True(editor.HandleKey((int)'Z', ctrl: true, shift: false));
        Assert.Equal(Sample, editor.Code);
        Assert.True(editor.HandleKey((int)'Z', ctrl: true, shift: true));
        Assert.Equal(edited, editor.Code);
    }

    /// <summary>Escape closes one layer per press, in the order the key handler always tried
    /// them — which is what makes repeated Escape walk out of the layers instead of clearing
    /// them all at once.</summary>
    [Fact]
    public void Escape_ClosesOneLayerAtATime()
    {
        var probe = new Probe();
        probe.Editor.Code = "M(\nepsilon";
        probe.Editor.AddSignatureHelpProvider(new AnySignature());
        probe.Editor.Find("epsilon");
        End(probe);
        probe.Editor.ShowSignatureHelp();
        Assert.True(probe.Editor.DebugSignatureActive);

        Assert.True(probe.Editor.HandleKey(Escape, ctrl: false, shift: false));
        Assert.False(probe.Editor.DebugSignatureActive);
        Assert.NotEmpty(probe.Editor.SearchQuery); // one layer, one press

        Assert.True(probe.Editor.HandleKey(Escape, ctrl: false, shift: false));
        Assert.Empty(probe.Editor.SearchQuery);

        // Nothing left to dismiss: the key is not claimed, so an enclosing dialog still sees it.
        Assert.False(probe.Editor.HandleKey(Escape, ctrl: false, shift: false));
    }

    [Fact]
    public void F3_IsOnlyClaimedOnceASearchHasMatches()
    {
        var probe = new Probe();
        Assert.False(probe.Editor.HandleKey(F3, ctrl: false, shift: false));
        Searched(probe);
        Assert.True(probe.Editor.HandleKey(F3, ctrl: false, shift: false));
    }

    /// <summary>Tab is a command when the editor is editable and nothing at all when it is not —
    /// which is what lets a read-only code panel hand Tab back for focus movement.</summary>
    [Fact]
    public void Tab_IndentsWhenEditableAndBubblesWhenNot()
    {
        var editable = new Probe().Editor;
        Assert.True(editable.HandleKey(Tab, ctrl: false, shift: false));
        Assert.StartsWith("    alpha", editable.Code, StringComparison.Ordinal);
        Assert.False(new Probe(readOnly: true).Editor.HandleKey(Tab, ctrl: false, shift: false));
    }

    [Fact]
    public void PlainBackspaceAndDelete_StayOnTheEditingPath()
    {
        var editor = new Probe().Editor;
        Assert.True(editor.HandleKey(Delete, ctrl: false, shift: false));
        Assert.StartsWith("lpha", editor.Code, StringComparison.Ordinal);

        var locked = new Probe(readOnly: true).Editor;
        Assert.False(locked.HandleKey(Delete, ctrl: false, shift: false));
        Assert.Equal(Sample, locked.Code);
    }

    [Fact]
    public void ArrowKeys_AreNotCommands()
    {
        var editor = new Probe().Editor;
        Assert.True(editor.HandleKey(Down, ctrl: false, shift: false));
        Assert.Equal(1, editor.CaretLine);
        Assert.Equal(Sample, editor.Code);
    }

    [Fact]
    public void AnUnboundChord_IsNotClaimed()
    {
        var editor = new Probe().Editor;
        Assert.False(editor.HandleKey(F1, ctrl: false, shift: false));
        Assert.False(editor.HandleKey((int)'Q', ctrl: true, shift: false));
    }

    // ── Go to Definition ──

    [Theory]
    [InlineData(CodeEditorPreset.Current)]
    [InlineData(CodeEditorPreset.VisualStudio2022)]
    public void A36_BothPresetsBindGoToDefinitionToF12(CodeEditorPreset preset) =>
        Assert.Contains(
            CodeEditorKeymapPresets.For(preset),
            b =>
                b.Command == CodeEditorCommand.GoToDefinition
                && b.Sequence.First == KeyChord.Parse("F12")
                && b.Sequence.Second is null
        );

    /// <summary>Looking a definition up is reading, so F12 works where typing does not: game scripts open
    /// read-only.</summary>
    [Fact]
    public void A36_F12_RunsGoToDefinition_OnAReadOnlyEditorToo()
    {
        var editor = new Probe(readOnly: true).Editor;
        var missed = new List<string>();
        editor.DefinitionMissed += missed.Add;

        Assert.True(editor.HandleKey(F12, ctrl: false, shift: false));
        Assert.Equal(["No definition found"], missed);
    }

    /// <summary>The shipped F12 is exact, unlike the older broad rows: Ctrl, Shift and Alt+F12 stay free.</summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void A36_AModifiedF12_IsNotGoToDefinition(bool ctrl, bool shift, bool alt)
    {
        var editor = new Probe().Editor;
        var missed = new List<string>();
        editor.DefinitionMissed += missed.Add;

        Assert.False(editor.HandleKey(F12, ctrl, shift, alt));
        Assert.Empty(missed);
    }

    [Fact]
    public void A36_GoToDefinition_CanBeRebound()
    {
        var editor = new Probe().Editor;
        var missed = new List<string>();
        editor.DefinitionMissed += missed.Add;
        editor.ApplyBindings(
            CodeEditorPreset.Current,
            [new CodeEditorBinding(CodeEditorCommand.GoToDefinition, new KeySequence(KeyChord.Parse("Ctrl+F12")))],
            new HashSet<CodeEditorCommand> { CodeEditorCommand.GoToDefinition }
        );

        Assert.False(editor.HandleKey(F12, ctrl: false, shift: false)); // the shipped chord left with the reassignment
        Assert.True(editor.HandleKey(F12, ctrl: true, shift: false));
        Assert.Single(missed);
    }
}
