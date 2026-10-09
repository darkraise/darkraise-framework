namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Symbols;

/// <summary>The built-in indentation-based outline: nested scopes named from their (Allman-aware) declarations.</summary>
public class IndentSymbolProviderTests
{
    private static SymbolContext Ctx(params string[] lines) =>
        new()
        {
            Language = CodeLanguage.CSharp,
            LineCount = lines.Length,
            GetLine = i => lines[i],
        };

    [Fact]
    public void ExtractsNestedClassAndMethod_Allman()
    {
        var syms = new IndentSymbolProvider().GetSymbols(
            Ctx("class Foo", "{", "    void Bar()", "    {", "        x();", "    }", "}")
        );
        var cls = Assert.Single(syms);
        Assert.Equal("class Foo", cls.Name);
        Assert.Equal(SymbolKind.Class, cls.Kind);
        var bar = Assert.Single(cls.Children);
        Assert.Equal("void Bar()", bar.Name);
        Assert.Equal(SymbolKind.Method, bar.Kind);
        Assert.Equal(2, bar.Line);
    }

    [Fact]
    public void ExtractsKAndR()
    {
        var syms = new IndentSymbolProvider().GetSymbols(Ctx("class Foo {", "    void Bar() {", "        x();", "    }", "}"));
        var cls = Assert.Single(syms);
        Assert.Equal("class Foo", cls.Name); // trailing "{" stripped
        Assert.Equal("void Bar()", Assert.Single(cls.Children).Name);
    }

    [Fact]
    public void PythonStyle_UsesColonScopes()
    {
        var syms = new IndentSymbolProvider().GetSymbols(Ctx("class C:", "    def m(self):", "        pass"));
        var cls = Assert.Single(syms);
        Assert.Equal("class C", cls.Name); // trailing ":" stripped
        var m = Assert.Single(cls.Children);
        Assert.Equal("def m(self)", m.Name);
        Assert.Equal(SymbolKind.Method, m.Kind);
    }

    [Fact]
    public void NoScopes_NoSymbols()
    {
        Assert.Empty(new IndentSymbolProvider().GetSymbols(Ctx("a = 1", "b = 2")));
    }

    [Fact]
    public void ExtractsNestedClassAndMethod_WithTabs()
    {
        var syms = new IndentSymbolProvider().GetSymbols(Ctx("class Foo", "{", "\tvoid Bar()", "\t{", "\t\tx();", "\t}", "}"));
        var cls = Assert.Single(syms);
        Assert.Equal("class Foo", cls.Name);
        Assert.Equal(SymbolKind.Class, cls.Kind);
        var bar = Assert.Single(cls.Children);
        Assert.Equal("void Bar()", bar.Name);
        Assert.Equal(SymbolKind.Method, bar.Kind);
        Assert.Equal(2, bar.Line);
    }

    [Fact]
    public void CommentWithIndentedBlock_IsNotASymbol()
    {
        // A comment that happens to contain "class" must not become a Class symbol even with code beneath it.
        var syms = new IndentSymbolProvider().GetSymbols(Ctx("// describes a class", "    a = 1", "    b = 2"));
        Assert.DoesNotContain(syms, s => s.Name.Contains("describes"));
    }
}
