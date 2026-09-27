namespace Darkraise.Tests.Win32UI;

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
