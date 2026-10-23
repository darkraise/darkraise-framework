namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Outline &amp; breadcrumbs: the symbol tree, the breadcrumb scope chain, and the Go-to-Symbol quick-pick
/// (open, filter, navigate, accept). The picker render and breadcrumb bar render are verified by inspection.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayOutlineTests
{
    private const int CtrlShiftO = 0x4F,
        Enter = 0x0D,
        Down = 0x28,
        Esc = 0x1B;

    public CodeDisplayOutlineTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    // class Foo { void Bar() { x(); } }  (Allman)
    private const string Sample = "class Foo\n{\n    void Bar()\n    {\n        x();\n    }\n}";

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
        };

    // Editable, because the context menu offers "Go to Symbol" only on an editable buffer; the clipboard
    // hooks keep the menu build off the real system clipboard.
    private static CodeDisplay EditableEditor(string code) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
            ClipboardGet = () => null,
            ClipboardSet = _ => true,
        };

    [Fact]
    public void DocumentSymbols_BuildTree()
    {
        var cd = Editor(Sample);
        var cls = Assert.Single(cd.DocumentSymbols);
        Assert.Equal("class Foo", cls.Name);
        Assert.Equal("void Bar()", Assert.Single(cls.Children).Name);
    }

    [Fact]
    public void SymbolsAt_GivesScopeChain()
    {
        var cd = Editor(Sample);
        Assert.Equal(["class Foo", "void Bar()"], cd.DebugBreadcrumb(4)); // the "x();" line
        Assert.Equal(["class Foo"], cd.DebugBreadcrumb(0)); // the class declaration line
    }

    [Fact]
    public void GoToSymbol_OpensWithAllSymbols()
    {
        var cd = Editor(Sample);
        cd.HandleKey(CtrlShiftO, ctrl: true, shift: true);
        Assert.True(cd.DebugSymbolPickerActive);
        Assert.Equal(["class Foo", "void Bar()"], cd.DebugSymbolPickerItems().ToArray());
    }

    [Fact]
    public void GoToSymbol_FiltersAndAccepts()
    {
        var cd = Editor(Sample);
        cd.HandleKey(CtrlShiftO, ctrl: true, shift: true);
        cd.OnChar('B'); // filter to "Bar"
        Assert.Equal(["void Bar()"], cd.DebugSymbolPickerItems().ToArray());
        cd.HandleKey(Enter, false, false); // accept → jump to the method
        Assert.False(cd.DebugSymbolPickerActive);
        Assert.Equal(2, cd.CaretLine);
    }

    [Fact]
    public void GoToSymbol_EscDismisses()
    {
        var cd = Editor(Sample);
        cd.HandleKey(CtrlShiftO, ctrl: true, shift: true);
        cd.HandleKey(Esc, false, false);
        Assert.False(cd.DebugSymbolPickerActive);
    }

    [Fact]
    public void GoToSymbol_DownMovesSelection()
    {
        var cd = Editor(Sample);
        cd.HandleKey(CtrlShiftO, ctrl: true, shift: true);
        cd.HandleKey(Down, false, false); // select "void Bar()"
        cd.HandleKey(Enter, false, false);
        Assert.Equal(2, cd.CaretLine);
    }

    [Fact]
    public void ShowBreadcrumbs_DefaultsFalse()
    {
        Assert.False(Editor(Sample).ShowBreadcrumbs);
    }

    [Fact]
    public void Breadcrumb_IncludesScopeOnClosingBrace()
    {
        var cd = Editor(Sample);
        Assert.Equal(["class Foo", "void Bar()"], cd.DebugBreadcrumb(5)); // the method's "}" line
        Assert.Equal(["class Foo"], cd.DebugBreadcrumb(6)); // the class's "}" line
    }

    [Fact]
    public void Breadcrumb_EmptyOutsideAnyScope()
    {
        var cd = Editor("using System;\n\nclass Foo\n{\n    x();\n}");
        Assert.Empty(cd.DebugBreadcrumb(0));
    }

    private sealed class FixedSymbolProvider : IDocumentSymbolProvider
    {
        public IReadOnlyList<DocumentSymbol> GetSymbols(SymbolContext context) =>
            [
                new DocumentSymbol
                {
                    Name = "Custom",
                    Kind = SymbolKind.Class,
                    Line = 0,
                },
            ];
    }

    [Fact]
    public void CustomProvider_OverridesBuiltinAfterClear()
    {
        var cd = Editor(Sample);
        cd.ClearDocumentSymbolProviders();
        cd.AddDocumentSymbolProvider(new FixedSymbolProvider());
        Assert.Equal("Custom", Assert.Single(cd.DocumentSymbols).Name);
    }

    [Fact]
    public void ClearProviders_EmptyOutline()
    {
        var cd = Editor(Sample);
        cd.ClearDocumentSymbolProviders();
        Assert.Empty(cd.DocumentSymbols);
        Assert.Empty(cd.DebugBreadcrumb(4));
    }

    [Fact]
    public void CustomSymbolWithoutEndLine_StillCoversItsLine()
    {
        // EndLine left unset must default to Line so the symbol is still found by containment.
        var sym = new DocumentSymbol { Name = "X", Line = 3 };
        Assert.Equal(3, sym.EndLine);
    }

    // ── Outline refresh and overlapping spans ──

    private sealed class SwappableSymbolProvider(IReadOnlyList<DocumentSymbol> symbols) : IDocumentSymbolProvider
    {
        public IReadOnlyList<DocumentSymbol> Symbols { get; set; } = symbols;

        public int Calls { get; private set; }

        public IReadOnlyList<DocumentSymbol> GetSymbols(SymbolContext context)
        {
            Calls++;
            return Symbols;
        }
    }

    private static DocumentSymbol Sym(string name, int line, int endLine, params DocumentSymbol[] children) =>
        new()
        {
            Name = name,
            Line = line,
            EndLine = endLine,
            Children = children,
        };

    private static CodeDisplay WithOutline(params DocumentSymbol[] outline)
    {
        var cd = Editor(string.Join("\n", Enumerable.Repeat("x", 16)));
        cd.ClearDocumentSymbolProviders();
        cd.AddDocumentSymbolProvider(new SwappableSymbolProvider(outline));
        return cd;
    }

    /// <summary>
    /// The Lua outline's shape: a class spans from its Class( line to its last out-of-line method, so it also
    /// covers a local function declared between two of its methods. Each level takes the smallest span that
    /// holds the line, which for an outline without overlaps is the same answer as the first match.
    /// </summary>
    [Fact]
    public void A10_SymbolsAt_PicksTheSmallestSpanAtEachLevel()
    {
        var cd = WithOutline(Sym("Charge", 0, 12, Sym("Use", 3, 5), Sym("Reset", 10, 12)), Sym("helper", 7, 8));

        Assert.Equal(["Charge", "Use"], cd.DebugBreadcrumb(4));
        Assert.Equal(["helper"], cd.DebugBreadcrumb(7));
        Assert.Equal(["Charge"], cd.DebugBreadcrumb(9));
        Assert.Equal(["Charge", "Reset"], cd.DebugBreadcrumb(11));
        Assert.Empty(cd.DebugBreadcrumb(14));
    }

    [Fact]
    public void SymbolsAt_EqualSpansKeepTheFirst()
    {
        var cd = WithOutline(Sym("first", 2, 4), Sym("second", 2, 4));

        Assert.Equal(["first"], cd.DebugBreadcrumb(3));
    }

    [Fact]
    public void A8_InvalidateDocumentSymbols_MakesTheNextReadAskTheProviderAgain()
    {
        var provider = new SwappableSymbolProvider([Sym("before", 0, 0)]);
        var cd = Editor(Sample);
        cd.ClearDocumentSymbolProviders();
        cd.AddDocumentSymbolProvider(provider);
        Assert.Equal("before", Assert.Single(cd.DocumentSymbols).Name);

        provider.Symbols = [Sym("after", 0, 0)];
        Assert.Equal("before", Assert.Single(cd.DocumentSymbols).Name); // cached until told otherwise
        int callsBefore = provider.Calls;

        cd.InvalidateDocumentSymbols();
        Assert.Equal(callsBefore, provider.Calls); // invalidating builds nothing

        Assert.Equal("after", Assert.Single(cd.DocumentSymbols).Name);
        Assert.Equal(callsBefore + 1, provider.Calls);
    }

    [Fact]
    public void InvalidateDocumentSymbols_RaisesTheEventEveryTime()
    {
        var cd = Editor(Sample);
        int raised = 0;
        cd.DocumentSymbolsChanged += () => raised++;

        cd.InvalidateDocumentSymbols();
        cd.InvalidateDocumentSymbols();

        Assert.Equal(2, raised);
    }

    [Fact]
    public void AnEdit_RaisesDocumentSymbolsChanged_OncePerReadOutline()
    {
        var cd = EditableEditor(Sample);
        _ = cd.DocumentSymbols;
        int raised = 0;
        cd.DocumentSymbolsChanged += () => raised++;

        cd.OnChar('a');
        Assert.Equal(1, raised);
        cd.OnChar('b'); // still stale and unread: nothing new to report
        Assert.Equal(1, raised);

        _ = cd.DocumentSymbols;
        cd.OnChar('c');
        Assert.Equal(2, raised);
    }

    [Fact]
    public void AProviderOrLanguageChange_RaisesDocumentSymbolsChanged()
    {
        var cd = Editor(Sample);
        int raised = 0;
        cd.DocumentSymbolsChanged += () => raised++;

        _ = cd.DocumentSymbols;
        cd.ClearDocumentSymbolProviders();
        Assert.Equal(1, raised);

        _ = cd.DocumentSymbols;
        cd.AddDocumentSymbolProvider(new FixedSymbolProvider());
        Assert.Equal(2, raised);

        _ = cd.DocumentSymbols;
        cd.Language = CodeLanguage.Lua;
        Assert.Equal(3, raised);
    }

    [Fact]
    public void GoToSymbolRequested_ReplacesThePickerOnTheChord()
    {
        var cd = Editor(Sample);
        int requests = 0;
        cd.GoToSymbolRequested += () => requests++;

        cd.HandleKey(CtrlShiftO, ctrl: true, shift: true);

        Assert.Equal(1, requests);
        Assert.False(cd.DebugSymbolPickerActive);
    }

    [Fact]
    public void GoToSymbolRequested_ReplacesThePickerOnTheContextMenu()
    {
        var cd = EditableEditor(Sample);
        int requests = 0;
        cd.GoToSymbolRequested += () => requests++;

        cd.OnMouseDown(MouseButton.Right, 5, 5);
        Assert.Single(cd.DebugLastContextMenu!.Items, i => i.Text == "Go to Symbol").Command!.Execute(null);

        Assert.Equal(1, requests);
        Assert.False(cd.DebugSymbolPickerActive);
    }

    [Fact]
    public void GoToSymbol_WithoutAHandler_TheContextMenuOpensThePicker()
    {
        var cd = EditableEditor(Sample);

        cd.OnMouseDown(MouseButton.Right, 5, 5);
        Assert.Single(cd.DebugLastContextMenu!.Items, i => i.Text == "Go to Symbol").Command!.Execute(null);

        Assert.True(cd.DebugSymbolPickerActive);
    }
}
