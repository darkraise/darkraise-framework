namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UIShowcase.CodeEditor;
using Darkraise.Win32UIShowcase.CodeEditor.Providers;

/// <summary>The small pure providers the code editor registers (spec §6): all HWND-free.</summary>
public class CodeEditorProviderTests
{
    // ── Completion ──

    private static CompletionContext Completion(string lineText, int column, string prefix) =>
        new()
        {
            Prefix = prefix,
            Line = 0,
            Column = column,
            LineText = lineText,
            Language = CodeLanguage.CSharp,
            LineCount = 1,
            GetLine = _ => lineText,
        };

    [Fact]
    public void Completion_MemberAccessOnE_OffersTheFiveTypedMembers()
    {
        var provider = new KeyEventArgsCompletionProvider();
        var items = provider.GetCompletions(Completion("e.Ke", 4, "Ke")).ToList();

        Assert.Equal(["Key", "KeyChar", "KeyCode", "KeyData", "KeyValue"], items.Select(i => i.Label));
        Assert.Equal(["Key", "char", "int", "KeyData", "int"], items.Select(i => i.Detail));
        Assert.All(items, i => Assert.Equal(CompletionItemKind.Property, i.Kind));
        Assert.All(items, i => Assert.True(i.SortPriority < 0, "members must outrank the built-in providers"));
    }

    [Fact]
    public void Completion_NarrowsWithThePrefix()
    {
        var provider = new KeyEventArgsCompletionProvider();
        Assert.Equal(["KeyChar", "KeyCode"], provider.GetCompletions(Completion("e.KeyC", 6, "KeyC")).Select(i => i.Label));
    }

    [Theory]
    [InlineData("evt.Ke", 6, "Ke")] // wrong receiver
    [InlineData("Ke", 2, "Ke")] // no member access
    [InlineData(".Ke", 3, "Ke")] // dot with no receiver
    public void Completion_OutsideAMemberAccessOnE_OffersNothing(string line, int column, string prefix)
    {
        Assert.Empty(new KeyEventArgsCompletionProvider().GetCompletions(Completion(line, column, prefix)));
    }

    // ── Signature help ──

    [Fact]
    public void SignatureHelp_ForComplete_ReturnsTheSeededSignature()
    {
        var help = new CompleteSignatureHelpProvider().GetSignatureHelp(Signature("Complete", 0));

        Assert.NotNull(help);
        Assert.Equal("Complete(KeyEventArgs source, bool auto = true)", help!.Label);
        Assert.Equal(["KeyEventArgs source", "bool auto = true"], help.Parameters.Select(p => p.Label));
    }

    [Fact]
    public void SignatureHelp_ForOtherCalls_ReturnsNull()
    {
        Assert.Null(new CompleteSignatureHelpProvider().GetSignatureHelp(Signature("MoveCaret", 0)));
    }

    private static SignatureHelpContext Signature(string function, int activeParameter) =>
        new()
        {
            Line = 0,
            Column = 0,
            LineText = "",
            Language = CodeLanguage.CSharp,
            FunctionName = function,
            ActiveParameter = activeParameter,
            LineCount = 1,
            GetLine = _ => "",
            CallLine = 0,
            CallColumn = 0,
        };

    // ── Outline / breadcrumbs ──

    private static SymbolContext Symbols(string code)
    {
        var lines = code.Replace("\r\n", "\n").Split('\n');
        return new SymbolContext
        {
            Language = CodeLanguage.CSharp,
            LineCount = lines.Length,
            GetLine = i => lines[i],
        };
    }

    [Fact]
    public void Outline_MainDocument_NamespaceClassAndMembers()
    {
        var symbols = new CSharpOutlineProvider().GetSymbols(Symbols(SeedData.CodeEditorCode));

        var ns = Assert.Single(symbols);
        Assert.Equal("Darkraise.Win32UI.Controls", ns.Name);
        Assert.Equal(SymbolKind.Namespace, ns.Kind);
        var type = Assert.Single(ns.Children);
        Assert.Equal("CodeEditor", type.Name);
        Assert.Equal(SymbolKind.Class, type.Kind);
        Assert.Contains(
            type.Children,
            m => m.Name == "OnKeyDown" && m.Kind == SymbolKind.Method && m.Line == 27 && m.EndLine == 47
        );
        Assert.Contains(type.Children, m => m.Name == "Complete" && m.Kind == SymbolKind.Method);
        Assert.Contains(type.Children, m => m.Name == "CaretLine" && m.Kind == SymbolKind.Property);
    }

    [Fact]
    public void Outline_CaretInsideOnKeyDown_ScopesNamespaceClassMethod()
    {
        // Line 45 (0-based) is inside the OnKeyDown body — the breadcrumb chain the spec mocks.
        var symbols = new CSharpOutlineProvider().GetSymbols(Symbols(SeedData.CodeEditorCode));
        var ns = symbols[0];
        var type = ns.Children[0];
        var method = type.Children.Single(m => m.Name == "OnKeyDown");

        Assert.InRange(45, ns.Line, ns.EndLine);
        Assert.InRange(45, type.Line, type.EndLine);
        Assert.InRange(45, method.Line, method.EndLine);
    }

    [Theory]
    [InlineData(1, "CompletionSession")]
    [InlineData(2, "InputRouter")]
    [InlineData(3, "ThemeRenderer")]
    public void Outline_OtherSeeds_FindTheirClass(int docIndex, string className)
    {
        var symbols = new CSharpOutlineProvider().GetSymbols(Symbols(SeedData.Documents[docIndex].Code));
        var ns = Assert.Single(symbols);
        Assert.Equal(className, Assert.Single(ns.Children).Name);
    }

    // ── Inlay hints ──

    [Fact]
    public void InlayHints_TheTwoSeededCallSites_GetParameterNames()
    {
        var lines = SeedData.CodeEditorCode.Replace("\r\n", "\n").Split('\n');
        var hints = new ParameterInlayHintProvider()
            .GetInlayHints(
                new InlayHintContext
                {
                    FirstLine = 0,
                    LastLine = lines.Length - 1,
                    Language = CodeLanguage.CSharp,
                    LineCount = lines.Length,
                    GetLine = i => lines[i],
                }
            )
            .ToList();

        Assert.Equal(2, hints.Count);
        var offset = Assert.Single(hints, h => h.Text == "offset:");
        var above = Assert.Single(hints, h => h.Text == "above:");
        Assert.Equal("1", lines[offset.Line].Substring(offset.Column, 1));
        Assert.Equal("false", lines[above.Line].Substring(above.Column, 5));
        Assert.All(hints, h => Assert.Equal(InlayHintKind.Parameter, h.Kind));
    }

    [Fact]
    public void InlayHints_RespectTheRequestedLineWindow()
    {
        var lines = SeedData.CodeEditorCode.Replace("\r\n", "\n").Split('\n');
        var hints = new ParameterInlayHintProvider().GetInlayHints(
            new InlayHintContext
            {
                FirstLine = 0,
                LastLine = 10,
                Language = CodeLanguage.CSharp,
                LineCount = lines.Length,
                GetLine = i => lines[i],
            }
        );
        Assert.Empty(hints);
    }

    // ── Code lens ──

    [Fact]
    public void CodeLens_TwoLensesAboveOnKeyDown_CommandsRouteToTheHost()
    {
        var invoked = new List<string>();
        var lines = SeedData.CodeEditorCode.Replace("\r\n", "\n").Split('\n');
        var lenses = new ReferencesCodeLensProvider(invoked.Add)
            .GetCodeLenses(
                new CodeLensContext
                {
                    Language = CodeLanguage.CSharp,
                    LineCount = lines.Length,
                    GetLine = i => lines[i],
                }
            )
            .ToList();

        Assert.Equal(["3 references", "2 tests"], lenses.Select(l => l.Text));
        Assert.All(lenses, l => Assert.Equal(27, l.Line));
        lenses[0].Command!.Invoke();
        lenses[1].Command!.Invoke();
        Assert.Equal(["references", "tests"], invoked);
    }
}
