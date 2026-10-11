namespace Darkraise.Win32UI.Tests.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Verifies multi-line constructs carry their state across lines (the crux of stateful, editor-ready
/// tokenization). Each test checks a token on the CONTINUATION line, which only resolves correctly
/// if the previous line's end-state was threaded in.
/// </summary>
public class TokenizerMultiLineTests
{
    [Fact]
    public void CSharp_BlockComment_SpansLines()
    {
        const string code = "/* start\n   middle\n   end */ var x = 1;";
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(CodeLanguage.CSharp, code, 1, "middle"));
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(CodeLanguage.CSharp, code, 2, "end"));
        // Code after the closing */ is no longer a comment.
        Assert.NotEqual(TokenKind.Comment, Tok.KindInDoc(CodeLanguage.CSharp, code, 2, "var"));
    }

    [Fact]
    public void CSharp_VerbatimString_SpansLines()
    {
        const string code = "var s = @\"line one\nline two\";";
        Assert.Equal(TokenKind.StringLiteral, Tok.KindInDoc(CodeLanguage.CSharp, code, 1, "line two"));
    }

    [Fact]
    public void JavaScript_TemplateLiteral_SpansLines()
    {
        const string code = "const t = `first\nsecond`;";
        Assert.Equal(TokenKind.StringLiteral, Tok.KindInDoc(CodeLanguage.JavaScript, code, 1, "second"));
    }

    [Fact]
    public void JavaScript_BlockComment_SpansLines()
    {
        const string code = "/* a\nb */ const x = 1;";
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(CodeLanguage.JavaScript, code, 1, "b"));
        Assert.NotEqual(TokenKind.Comment, Tok.KindInDoc(CodeLanguage.JavaScript, code, 1, "const"));
    }

    [Fact]
    public void TypeScript_TemplateLiteral_SpansLines()
    {
        const string code = "const t = `first\nsecond`;";
        Assert.Equal(TokenKind.StringLiteral, Tok.KindInDoc(CodeLanguage.TypeScript, code, 1, "second"));
    }

    [Fact]
    public void Python_TripleQuoted_SpansLines()
    {
        const string code = "doc = \"\"\"first line\nsecond line\"\"\"";
        Assert.Equal(TokenKind.StringLiteral, Tok.KindInDoc(CodeLanguage.Python, code, 1, "second line"));
    }

    [Fact]
    public void Xml_Comment_SpansLines()
    {
        const string code = "<!-- first\nsecond -->\n<tag/>";
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(CodeLanguage.Xml, code, 1, "second"));
        Assert.Equal(TokenKind.Tag, Tok.KindInDoc(CodeLanguage.Xml, code, 2, "tag"));
    }

    [Fact]
    public void Xml_Cdata_SpansLines()
    {
        const string code = "<![CDATA[ first\nsecond ]]>";
        Assert.Equal(TokenKind.StringLiteral, Tok.KindInDoc(CodeLanguage.Xml, code, 1, "second"));
    }

    [Fact]
    public void Sql_BlockComment_SpansLines()
    {
        const string code = "/* a\nb */ SELECT 1;";
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(CodeLanguage.Sql, code, 1, "b"));
        Assert.Equal(TokenKind.Keyword, Tok.KindInDoc(CodeLanguage.Sql, code, 1, "SELECT"));
    }

    [Fact]
    public void Css_BlockComment_SpansLines()
    {
        const string code = "/* a\nb */ .card { }";
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(CodeLanguage.Css, code, 1, "b"));
    }

    [Fact]
    public void Xml_ProcessingInstruction_SpansLines()
    {
        const string code = "<?xml\n  version=\"1.0\"\n?>\n<tag/>";
        Assert.Equal(TokenKind.Preprocessor, Tok.KindInDoc(CodeLanguage.Xml, code, 1, "version"));
        Assert.Equal(TokenKind.Tag, Tok.KindInDoc(CodeLanguage.Xml, code, 3, "tag"));
    }

    [Fact]
    public void Xml_Doctype_SpansLines()
    {
        const string code = "<!DOCTYPE html [\n  <!ENTITY x \"y\">\n]>\n<root/>";
        Assert.Equal(TokenKind.Preprocessor, Tok.KindInDoc(CodeLanguage.Xml, code, 1, "ENTITY"));
        Assert.Equal(TokenKind.Tag, Tok.KindInDoc(CodeLanguage.Xml, code, 3, "root"));
    }

    [Fact]
    public void Bash_SingleQuotedString_SpansLines()
    {
        const string code = "echo 'first\nsecond'";
        Assert.Equal(TokenKind.StringLiteral, Tok.KindInDoc(CodeLanguage.Bash, code, 1, "second"));
    }

    [Fact]
    public void Bash_DoubleQuotedString_SpansLines()
    {
        const string code = "echo \"first\nsecond\"";
        Assert.Equal(TokenKind.StringLiteral, Tok.KindInDoc(CodeLanguage.Bash, code, 1, "second"));
    }

    [Fact]
    public void FreshState_DoesNotLeakAcrossDocuments()
    {
        // An unterminated block comment in one document must not bleed into the next call
        // (each Document() starts from default state).
        _ = Tok.Document(CodeLanguage.CSharp, "/* unterminated");
        Assert.Equal(TokenKind.Keyword, Tok.KindInDoc(CodeLanguage.CSharp, "class X {}", 0, "class"));
    }
}
