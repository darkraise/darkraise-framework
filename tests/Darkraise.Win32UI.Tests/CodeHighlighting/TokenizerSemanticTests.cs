namespace Darkraise.Win32UI.Tests.CodeHighlighting;

using System.Linq;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// Per-language semantic checks. These assert only UNAMBIGUOUS colouring (keywords, strings,
/// comments, numbers, constants, tags) so they pin real behaviour without being brittle about
/// debatable categorizations.
/// </summary>
public class TokenizerSemanticTests
{
    // ── C# ──
    [Fact]
    public void CSharp_Keywords_Types_Literals()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.CSharp, "public sealed class Foo", "public"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.CSharp, "public sealed class Foo", "class"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.CSharp, "if (x) return y;", "if"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.CSharp, "if (x) return y;", "return"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.CSharp, "int count = 0;", "int"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.CSharp, "int count = 42;", "42"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.CSharp, "var s = \"hello\";", "\"hello\""));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.CSharp, "var ok = true;", "true"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.CSharp, "x = 1; // note", "// note"));
        Assert.Equal(TokenKind.DocComment, Tok.KindOf(CodeLanguage.CSharp, "/// <summary>doc</summary>", "<summary>"));
        Assert.Equal(TokenKind.Preprocessor, Tok.KindOf(CodeLanguage.CSharp, "#region Things", "#region"));
    }

    // ── C# control-flow keywords get the ninth hue (ControlKeyword); declaration/modifier keywords stay Keyword ──
    [Theory]
    [InlineData("if (x) y();", "if")]
    [InlineData("if (a) b(); else c();", "else")]
    [InlineData("for (int i = 0; i < n; i++) { }", "for")]
    [InlineData("while (go) step();", "while")]
    [InlineData("return value;", "return")]
    [InlineData("switch (x) { }", "switch")]
    [InlineData("case 1: break;", "case")]
    [InlineData("case 1: break;", "break")]
    [InlineData("continue;", "continue")]
    [InlineData("goto done;", "goto")]
    [InlineData("yield return x;", "yield")]
    [InlineData("await task;", "await")]
    [InlineData("throw ex;", "throw")]
    [InlineData("try { } catch (E e) { }", "try")]
    [InlineData("try { } catch (E e) { }", "catch")]
    [InlineData("try { } finally { }", "finally")]
    public void CSharp_ControlFlowKeywords_AreControlKeyword(string line, string keyword)
    {
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.CSharp, line, keyword));
    }

    [Theory]
    [InlineData("public sealed class Foo", "public")]
    [InlineData("public sealed class Foo", "sealed")]
    [InlineData("public sealed class Foo", "class")]
    [InlineData("private const int X = 3;", "const")]
    [InlineData("public static void M() { }", "static")]
    [InlineData("var x = 1;", "var")]
    [InlineData("using System;", "using")]
    [InlineData("namespace Demo;", "namespace")]
    public void CSharp_DeclarationKeywords_StayKeyword(string line, string keyword)
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.CSharp, line, keyword));
    }

    // ── JavaScript ──
    [Fact]
    public void JavaScript_Keywords_Strings_Comments()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.JavaScript, "function f() {}", "function"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.JavaScript, "const x = 1;", "const"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.JavaScript, "if (x) return;", "return"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.JavaScript, "let y = null;", "null"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.JavaScript, "let y = 42;", "42"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.JavaScript, "let s = \"hi\";", "\"hi\""));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.JavaScript, "let s = 'hi';", "'hi'"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.JavaScript, "x = 1; // note", "// note"));
    }

    // ── TypeScript ──
    [Fact]
    public void TypeScript_Keywords_Types()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.TypeScript, "interface User {}", "interface"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.TypeScript, "type Id = string;", "type"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.TypeScript, "let n: number = 0;", "number"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.TypeScript, "let s: string = \"\";", "string"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.TypeScript, "if (x) return;", "return"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.TypeScript, "// a comment", "// a comment"));
    }

    // ── JSON ──
    [Fact]
    public void Json_Keys_Values()
    {
        Assert.Equal(TokenKind.Property, Tok.KindOf(CodeLanguage.Json, "\"name\": \"value\"", "\"name\""));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Json, "\"name\": \"value\"", "\"value\""));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Json, "\"count\": 42", "42"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Json, "\"flag\": true", "true"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Json, "\"x\": null", "null"));
    }

    // ── XML / HTML ──
    [Fact]
    public void Xml_Tags_Attributes()
    {
        Assert.Equal(TokenKind.Tag, Tok.KindOf(CodeLanguage.Xml, "<div class=\"a\">", "div"));
        Assert.Equal(TokenKind.Attribute, Tok.KindOf(CodeLanguage.Xml, "<div class=\"a\">", "class"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Xml, "<div class=\"a\">", "\"a\""));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Xml, "<!-- hi -->", "hi"));
        Assert.Equal(TokenKind.Tag, Tok.KindOf(CodeLanguage.Html, "<span>x</span>", "span"));
    }

    // ── SQL (case-insensitive keywords) ──
    [Fact]
    public void Sql_Keywords_CaseInsensitive()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Sql, "SELECT * FROM t", "SELECT"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Sql, "select * from t", "select"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Sql, "select * from t", "from"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Sql, "WHERE name = 'Ada'", "'Ada'"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Sql, "WHERE total > 100", "100"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Sql, "-- a comment", "-- a comment"));
    }

    // ── Python ──
    [Fact]
    public void Python_Keywords_Constants_Strings()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Python, "def f(): pass", "def"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Python, "class C: pass", "class"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Python, "if x: y", "if"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Python, "x = None", "None"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Python, "x = True", "True"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Python, "x = 42", "42"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Python, "s = \"hi\"", "\"hi\""));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Python, "x = 1  # note", "# note"));
    }

    // ── CSS ──
    [Fact]
    public void Css_Selectors_Properties()
    {
        Assert.Equal(TokenKind.Attribute, Tok.KindOf(CodeLanguage.Css, ".card { color: red; }", "card"));
        Assert.Equal(TokenKind.Property, Tok.KindOf(CodeLanguage.Css, ".card { color: red; }", "color"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Css, ".x { width: 16px; }", "16px"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Css, "@media screen {", "media"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Css, "/* a comment */", "a comment"));
    }

    // ── YAML ──
    [Fact]
    public void Yaml_Keys_Values_Comments()
    {
        Assert.Equal(TokenKind.Property, Tok.KindOf(CodeLanguage.Yaml, "name: build", "name"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Yaml, "key: \"quoted\"", "\"quoted\""));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Yaml, "count: 3", "3"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Yaml, "flag: true", "true"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Yaml, "# a comment", "# a comment"));
        // A '#' only starts a comment when preceded by whitespace.
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Yaml, "key: value # real comment", "# real comment"));
        Assert.Equal(TokenKind.Default, Tok.KindOf(CodeLanguage.Yaml, "url: http://x/p#frag", "#frag"));
    }

    // ── Bash ──
    [Fact]
    public void Bash_Keywords_Variables_Strings()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Bash, "if [ -f x ]; then", "if"));
        Assert.Equal(TokenKind.Variable, Tok.KindOf(CodeLanguage.Bash, "echo $HOME", "$HOME"));
        Assert.Equal(TokenKind.Variable, Tok.KindOf(CodeLanguage.Bash, "echo ${NAME}", "${NAME}"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Bash, "echo \"hi\"", "\"hi\""));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Bash, "ls -la  # list", "# list"));
        Assert.Equal(TokenKind.Preprocessor, Tok.KindOf(CodeLanguage.Bash, "#!/usr/bin/env bash", "#!/usr/bin/env bash"));
    }

    // ── Plain text ──
    [Fact]
    public void PlainText_IsAllDefault()
    {
        var toks = Tok.Line(CodeLanguage.PlainText, "anything goes here 123 { } // not a comment");
        Assert.All(toks, t => Assert.Equal(TokenKind.Default, t.Kind));
    }

    // ── Space Rangers config / DAT ──
    [Fact]
    public void SrConfig_KeyValue_And_ColorTags()
    {
        Assert.Equal(TokenKind.Property, Tok.KindOf(CodeLanguage.SrConfig, "Desc=hello", "Desc"));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.SrConfig, "Desc=hello", "="));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.SrConfig, "Priority=5", "5"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.SrConfig, "ABMap ^{", "ABMap"));

        static CodeToken Cover(string line, string frag)
        {
            int idx = line.IndexOf(frag, System.StringComparison.Ordinal);
            return Tok.Line(CodeLanguage.SrConfig, line).First(t => t.Start <= idx && idx < t.End);
        }

        // <clr>text<clrEnd> → wrapped text rendered orange.
        const string clrLine = "Desc=<clr>Hot<clrEnd> tail";
        Assert.Equal(new Color(255, 165, 0), Cover(clrLine, "Hot").Color);
        Assert.Null(Cover(clrLine, "tail").Color); // text outside the tag keeps the default colour

        // <color=r,g,b>text</color> → wrapped text rendered in that RGB.
        const string colLine = "Name=<color=10,20,30>Red</color>";
        Assert.Equal(new Color(10, 20, 30), Cover(colLine, "Red").Color);

        // Colour tags also render in freeform description text (no Key=), e.g. the info dialog editor.
        const string freeLine = "Adds <clr>fire<clrEnd> and <color=0,0,255>ice</color> damage";
        Assert.Equal(new Color(255, 165, 0), Cover(freeLine, "fire").Color);
        Assert.Equal(new Color(0, 0, 255), Cover(freeLine, "ice").Color);
        Assert.Null(Cover(freeLine, "Adds").Color); // plain words keep the default colour

        // Bonus stat markers <bonXxx> are highlighted (Annotation), in freeform and in values.
        Assert.Equal(TokenKind.Annotation, Cover("Hull <bonHull> and <bonRadar> markers", "<bonHull>").Kind);
        Assert.Equal(TokenKind.Annotation, Cover("Hull <bonHull> and <bonRadar> markers", "<bonRadar>").Kind);
        Assert.Equal(TokenKind.Annotation, Cover("Desc=Gives <bonSkill1> bonus", "<bonSkill1>").Kind);
        // Not bonus tags: capital-B and lowercase-suffix variants.
        Assert.NotEqual(TokenKind.Annotation, Cover("text <Bonus> x", "Bonus").Kind);
        Assert.NotEqual(TokenKind.Annotation, Cover("text <bonuses> x", "bonuses").Kind);
    }
}
