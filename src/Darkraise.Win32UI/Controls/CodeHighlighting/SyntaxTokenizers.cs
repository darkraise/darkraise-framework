namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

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
    private static readonly SrScriptTokenizer _srScript = new();
    private static readonly SrMessageTokenizer _srMessage = new();

    private static readonly JavaTokenizer _java = new();
    private static readonly CTokenizer _c = new();
    private static readonly CppTokenizer _cpp = new();
    private static readonly GoTokenizer _go = new();
    private static readonly RustTokenizer _rust = new();
    private static readonly KotlinTokenizer _kotlin = new();
    private static readonly SwiftTokenizer _swift = new();
    private static readonly PhpTokenizer _php = new();
    private static readonly RubyTokenizer _ruby = new();
    private static readonly DartTokenizer _dart = new();
    private static readonly MarkdownTokenizer _markdown = new();
    private static readonly TomlTokenizer _toml = new();
    private static readonly DockerfileTokenizer _dockerfile = new();
    private static readonly IniTokenizer _ini = new();
    private static readonly GraphQlTokenizer _graphql = new();
    private static readonly FSharpTokenizer _fsharp = new();
    private static readonly VisualBasicTokenizer _vb = new();
    private static readonly PowerShellTokenizer _powershell = new();
    private static readonly LuaTokenizer _lua = new();

    private static readonly ConcurrentDictionary<CodeLanguage, IReadOnlySet<string>> _knownNames = new();

    /// <summary>
    /// Register the names a host application's runtime library exposes for <paramref name="language"/>,
    /// so its tokenizer can colour them <see cref="TokenKind.Builtin"/>. Process-wide and idempotent:
    /// a later call for the same language replaces the set, and the framework never inspects the names,
    /// which is what keeps the tokenizers independent of any game or host library.
    /// </summary>
    public static void RegisterKnownNames(CodeLanguage language, IReadOnlySet<string> names, StringComparer comparer)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(comparer);
        _knownNames[language] = new HashSet<string>(names, comparer);
    }

    internal static bool IsKnownName(CodeLanguage language, string name) =>
        _knownNames.TryGetValue(language, out var names) && names.Contains(name);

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
            CodeLanguage.SrScript => _srScript,
            CodeLanguage.SrMessage => _srMessage,
            CodeLanguage.Java => _java,
            CodeLanguage.C => _c,
            CodeLanguage.Cpp => _cpp,
            CodeLanguage.Go => _go,
            CodeLanguage.Rust => _rust,
            CodeLanguage.Kotlin => _kotlin,
            CodeLanguage.Swift => _swift,
            CodeLanguage.Php => _php,
            CodeLanguage.Ruby => _ruby,
            CodeLanguage.Dart => _dart,
            CodeLanguage.Markdown => _markdown,
            CodeLanguage.Toml => _toml,
            CodeLanguage.Dockerfile => _dockerfile,
            CodeLanguage.Ini => _ini,
            CodeLanguage.GraphQl => _graphql,
            CodeLanguage.FSharp => _fsharp,
            CodeLanguage.VisualBasic => _vb,
            CodeLanguage.PowerShell => _powershell,
            CodeLanguage.Lua => _lua,
            _ => _plain,
        };
}
