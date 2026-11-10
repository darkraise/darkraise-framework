namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Navigation;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Acceptance tests for the editor-level statements of the DST Lua follow-ups spec (2026-10-23), written from the spec
/// text alone: the outline's innermost-symbol rule, the Go to Definition command with its F12 binding, Ctrl+click and
/// the mouse state it leaves behind. Names read a&lt;n&gt;_what, one family per statement. The Alt cases hold a key
/// through <see cref="InputState.KeyDownOverrideForTest"/>, which is process-wide, hence the collection.
/// </summary>
[Collection("LiveInputState")]
public class DstLuaFollowupsAcceptanceTests
{
    private const int VkAlt = 0x12;
    private const int F12 = 0x7B;

    // Two spaces on line 0 so (0, 6) touches no word.
    private const string Sample = "alpha  beta\ngamma delta\nepsilon zeta";

    public DstLuaFollowupsAcceptanceTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class Answer(DefinitionResult? result) : IDefinitionProvider
    {
        public List<(int Line, int Column, string Word)> Asked { get; } = [];

        public DefinitionResult? GetDefinition(DefinitionContext context)
        {
            string line = context.GetLine(context.Line);
            int start = context.Column;
            while (start > 0 && char.IsLetter(line[start - 1]))
                start--;
            int end = context.Column;
            while (end < line.Length && char.IsLetter(line[end]))
                end++;
            Asked.Add((context.Line, context.Column, line[start..end]));
            return result;
        }
    }

    private sealed class Probe
    {
        public Probe(DefinitionResult? result, bool ctrl = false)
        {
            Ctrl = ctrl;
            Provider = new Answer(result);
            Editor = new CodeDisplay
            {
                Code = Sample,
                Language = CodeLanguage.Lua,
                Width = 600,
                Height = 400,
                UseBuiltInFindBar = false,
            };
            Editor.CtrlDownForTest = () => Ctrl;
            Editor.AddDefinitionProvider(Provider);
            Editor.DefinitionRequested += result =>
            {
                Requested.Add(result);
                CaptureAtJump = Editor.HoldsMouseCaptureForTest;
                DragAtJump = Editor.SelectionDragActiveForTest;
            };
            Editor.DefinitionMissed += message => Missed.Add(message);
        }

        public CodeDisplay Editor { get; }

        public Answer Provider { get; }

        public bool Ctrl { get; set; }

        public List<DefinitionResult> Requested { get; } = [];

        public List<string> Missed { get; } = [];

        public bool? CaptureAtJump { get; private set; }

        public bool? DragAtJump { get; private set; }

        public void Click(int line, int column)
        {
            var (x, y) = Editor.PointAtForTest(line, column);
            Editor.RouteMouseDownForTest(x, y);
            Editor.RouteMouseUpForTest(x, y);
        }

        public void Press(int line, int column)
        {
            var (x, y) = Editor.PointAtForTest(line, column);
            Editor.RouteMouseDownForTest(x, y);
        }

        public void Release(int line, int column)
        {
            var (x, y) = Editor.PointAtForTest(line, column);
            Editor.RouteMouseUpForTest(x, y);
        }
    }

    private static void HoldingAlt(System.Action body)
    {
        InputState.KeyDownOverrideForTest = vk => vk == VkAlt;
        try
        {
            body();
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // A10 / A12: the outline

    private sealed class FixedSymbols(IReadOnlyList<DocumentSymbol> symbols) : IDocumentSymbolProvider
    {
        public int Calls { get; private set; }

        public IReadOnlyList<DocumentSymbol> GetSymbols(SymbolContext context)
        {
            Calls++;
            return symbols;
        }
    }

    private static DocumentSymbol Sym(string name, int line, int endLine, params DocumentSymbol[] children) =>
        new()
        {
            Name = name,
            Line = line,
            EndLine = endLine,
            Kind = SymbolKind.Function,
            Children = children,
        };

    [Fact]
    public void a10_the_innermost_symbol_at_a_line_is_the_smallest_span_not_the_first_match()
    {
        // Charge spans lines 0-14 (its Class( call to its last method) and holds Use (4-6) and Reset (12-14); the local
        // function `between` (8-10) is declared between the two methods and so lies inside Charge's span too.
        var symbols = new[] { Sym("Charge", 0, 14, Sym("Use", 4, 6), Sym("Reset", 12, 14)), Sym("between", 8, 10) };
        var editor = new CodeDisplay
        {
            Code = string.Join("\n", Enumerable.Range(0, 16).Select(i => "-- line " + i)),
            Language = CodeLanguage.Lua,
            Width = 600,
            Height = 400,
        };
        editor.ClearDocumentSymbolProviders();
        editor.AddDocumentSymbolProvider(new FixedSymbols(symbols));

        Assert.Equal(["Charge", "Use"], editor.SymbolsAt(5).Select(s => s.Name));
        Assert.Equal(["between"], editor.SymbolsAt(9).Select(s => s.Name));
        Assert.Equal(["Charge", "Reset"], editor.SymbolsAt(13).Select(s => s.Name));
        Assert.Equal(["Charge"], editor.SymbolsAt(2).Select(s => s.Name));
        Assert.Empty(editor.SymbolsAt(15));
    }

    [Fact]
    public void a10_invalidating_the_outline_raises_the_event_and_the_next_read_asks_the_provider_again()
    {
        var provider = new FixedSymbols([Sym("only", 0, 1)]);
        var editor = new CodeDisplay
        {
            Code = Sample,
            Language = CodeLanguage.Lua,
            Width = 600,
            Height = 400,
        };
        editor.ClearDocumentSymbolProviders();
        editor.AddDocumentSymbolProvider(provider);
        _ = editor.DocumentSymbols;
        int callsBefore = provider.Calls;
        int raised = 0;
        editor.DocumentSymbolsChanged += () => raised++;

        editor.InvalidateDocumentSymbols();

        Assert.Equal(1, raised);
        _ = editor.DocumentSymbols;
        Assert.Equal(callsBefore + 1, provider.Calls);
    }

    [Fact]
    public void a12_a_new_editor_shows_no_breadcrumb_bar()
    {
        Assert.False(new CodeDisplay { Code = Sample, Language = CodeLanguage.Lua }.ShowBreadcrumbs);
    }

    // ------------------------------------------------------------------------------------------------------------
    // A28-A30, A35, A36, A43: Go to Definition in the editor

    [Fact]
    public void a29_ctrl_click_runs_go_to_definition_from_the_clicked_word_and_hands_another_document_to_the_host()
    {
        var p = new Probe(DefinitionResult.InDocument("components/health.lua", 41, 9), ctrl: true);

        p.Click(1, 2);

        var jump = Assert.Single(p.Requested);
        Assert.Equal("components/health.lua", jump.Document);
        Assert.Equal((41, 9), (jump.Line, jump.Column));
        var asked = Assert.Single(p.Provider.Asked);
        Assert.Equal((1, "gamma"), (asked.Line, asked.Word));
    }

    [Fact]
    public void a29_a_plain_click_only_moves_the_caret()
    {
        var p = new Probe(DefinitionResult.InDocument("components/health.lua", 41, 9), ctrl: false);

        p.Click(1, 2);

        Assert.Empty(p.Provider.Asked);
        Assert.Empty(p.Requested);
        Assert.Equal((1, 2), (p.Editor.CaretLine, p.Editor.CaretColumn));
    }

    [Fact]
    public void a29_alt_click_still_adds_a_caret_even_with_ctrl_held()
    {
        var p = new Probe(DefinitionResult.InDocument("components/health.lua", 41, 9), ctrl: true);

        HoldingAlt(() => p.Click(2, 3));

        Assert.Equal(2, p.Editor.CaretCount);
        Assert.Empty(p.Requested);
        Assert.Empty(p.Provider.Asked);
    }

    [Fact]
    public void a43_after_a_ctrl_click_jump_the_editor_holds_no_capture_or_drag_and_the_next_plain_click_places_the_caret()
    {
        var p = new Probe(DefinitionResult.InDocument("components/health.lua", 41, 9), ctrl: true);

        p.Press(1, 2);
        Assert.False(p.Editor.HoldsMouseCaptureForTest);
        Assert.False(p.Editor.SelectionDragActiveForTest);
        p.Release(1, 2);
        Assert.Single(p.Requested);
        Assert.False(p.CaptureAtJump);
        Assert.False(p.DragAtJump);
        Assert.False(p.Editor.HoldsMouseCaptureForTest);
        Assert.False(p.Editor.SelectionDragActiveForTest);

        p.Ctrl = false;
        p.Click(2, 4);

        Assert.False(p.Editor.HasSelection);
        Assert.Equal((2, 4), (p.Editor.CaretLine, p.Editor.CaretColumn));
        Assert.Single(p.Requested);
    }

    [Fact]
    public void a30_a_target_in_this_document_moves_the_caret_and_opens_nothing()
    {
        var p = new Probe(DefinitionResult.InThisDocument(2, 8));
        p.Editor.GoToLine(1);

        Assert.True(p.Editor.HandleKey(F12, ctrl: false, shift: false));

        Assert.Equal((2, 8), (p.Editor.CaretLine, p.Editor.CaretColumn));
        Assert.Empty(p.Requested);
        Assert.Empty(p.Missed);
    }

    [Fact]
    public void a35_a_message_or_no_answer_keeps_the_caret_and_reports_the_reason()
    {
        const string Engine = "AnimState:PlayAnimation is defined by the game engine; it has no Lua source.";
        var withMessage = new Probe(DefinitionResult.Missing(Engine));
        withMessage.Editor.GoToLine(2);
        (int line, int column) = (withMessage.Editor.CaretLine, withMessage.Editor.CaretColumn);

        withMessage.Editor.GoToDefinition();

        Assert.Equal([Engine], withMessage.Missed);
        Assert.Equal((line, column), (withMessage.Editor.CaretLine, withMessage.Editor.CaretColumn));
        Assert.Empty(withMessage.Requested);

        var silent = new Probe(null);
        silent.Editor.GoToDefinition();
        Assert.Equal(["No definition found"], silent.Missed);

        var none = new CodeDisplay
        {
            Code = Sample,
            Language = CodeLanguage.Lua,
            Width = 600,
            Height = 400,
        };
        var noProvider = new List<string>();
        none.DefinitionMissed += noProvider.Add;
        none.GoToDefinition();
        Assert.Equal(["No definition found"], noProvider);
    }

    [Theory]
    [InlineData(CodeEditorPreset.Current)]
    [InlineData(CodeEditorPreset.VisualStudio2022)]
    public void a36_go_to_definition_is_a_named_command_bound_to_f12_in_both_presets(CodeEditorPreset preset)
    {
        Assert.Contains(CodeEditorCommand.GoToDefinition, System.Enum.GetValues<CodeEditorCommand>());
        Assert.Equal("GoToDefinition", CodeEditorCommand.GoToDefinition.ToString());
        Assert.Contains(
            CodeEditorKeymapPresets.For(preset),
            b =>
                b.Command == CodeEditorCommand.GoToDefinition
                && b.Sequence.First == KeyChord.Parse("F12")
                && b.Sequence.Second is null
        );
    }

    [Fact]
    public void a36_f12_runs_the_command_and_a_reassigned_chord_replaces_it()
    {
        var p = new Probe(null);

        Assert.True(p.Editor.HandleKey(F12, ctrl: false, shift: false));
        Assert.Single(p.Missed);

        p.Editor.ApplyBindings(
            CodeEditorPreset.Current,
            [new CodeEditorBinding(CodeEditorCommand.GoToDefinition, new KeySequence(KeyChord.Parse("Ctrl+F12")))],
            new HashSet<CodeEditorCommand> { CodeEditorCommand.GoToDefinition }
        );

        Assert.False(p.Editor.HandleKey(F12, ctrl: false, shift: false));
        Assert.True(p.Editor.HandleKey(F12, ctrl: true, shift: false));
        Assert.Equal(2, p.Missed.Count);
    }
}
