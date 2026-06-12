namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Registry of built-in tokenizers. Each is stateless (carry-state is passed per call), so a
/// single shared instance per language is reused.
/// </summary>
public static class SyntaxTokenizers
{
    private static readonly PlainTextTokenizer _plain = new();
    private static readonly CSharpTokenizer _csharp = new();
    private static readonly JavaScriptTokenizer _javascript = new();
    private static readonly TypeScriptTokenizer _typescript = new();
    private static readonly JsonTokenizer _json = new();
    private static readonly XmlTokenizer _xml = new(CodeLanguage.Xml);
    private static readonly XmlTokenizer _html = new(CodeLanguage.Html);
    private static readonly SqlTokenizer _sql = new();
    private static readonly PythonTokenizer _python = new();
    private static readonly CssTokenizer _css = new();
    private static readonly YamlTokenizer _yaml = new();
    private static readonly BashTokenizer _bash = new();
    private static readonly SrConfigTokenizer _srConfig = new();

    /// <summary>The tokenizer for <paramref name="language"/> (plain text for unknown values).</summary>
    public static ISyntaxTokenizer For(CodeLanguage language) =>
        language switch
        {
            CodeLanguage.CSharp => _csharp,
            CodeLanguage.JavaScript => _javascript,
            CodeLanguage.TypeScript => _typescript,
            CodeLanguage.Json => _json,
            CodeLanguage.Xml => _xml,
            CodeLanguage.Html => _html,
            CodeLanguage.Sql => _sql,
            CodeLanguage.Python => _python,
            CodeLanguage.Css => _css,
            CodeLanguage.Yaml => _yaml,
            CodeLanguage.Bash => _bash,
            CodeLanguage.SrConfig => _srConfig,
            _ => _plain,
        };
}
