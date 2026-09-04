namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Source languages with a built-in syntax tokenizer. <see cref="PlainText"/> applies no
/// highlighting. New languages plug in by adding a value here and an <see cref="ISyntaxTokenizer"/>
/// registered in <see cref="SyntaxTokenizers"/>.
/// </summary>
public enum CodeLanguage
{
    PlainText,
    CSharp,
    JavaScript,
    TypeScript,
    Json,
    Xml,
    Html,
    Sql,
    Python,
    Css,
    Yaml,
    Bash,

    /// <summary>Space Rangers config/data: the DAT/CFG tree (`Section ^{ Key=Value }`) and key=value text.</summary>
    SrConfig,

    /// <summary>Space Rangers HD script: C-like syntax with nesting block comments, single- and
    /// double-quoted strings, and hex/binary literals with H and B suffixes.</summary>
    SrScript,

    /// <summary>Space Rangers message text: prose whose only markup is a substitution tag in angle
    /// brackets and a quoted literal. Not code, and deliberately not coloured as if it were.</summary>
    SrMessage,

    /// <summary>Java: line/block/Javadoc comments, annotations, string/char literals, numbers, keywords and types.</summary>
    Java,

    /// <summary>C: line/block comments, preprocessor directives, string/char literals, numbers, and built-in types.</summary>
    C,

    /// <summary>C++: preprocessor, line/block/doc comments, raw and regular strings, keywords, types and call sites.</summary>
    Cpp,

    /// <summary>Go: line/block comments, interpreted and raw (backtick) strings, runes, keywords, builtins and types.</summary>
    Go,

    /// <summary>Rust: doc/line/nested-block comments, raw strings, lifetimes, attributes, macros, keywords and types.</summary>
    Rust,

    /// <summary>Kotlin: line/block/KDoc comments, strings and raw strings, annotations, keywords and types.</summary>
    Kotlin,

    /// <summary>Swift: line/nested-block comments, strings, attributes, keywords and types.</summary>
    Swift,

    /// <summary>PHP: line (//, #) and block comments, PHP tags, $variables, strings, keywords and type hints.</summary>
    Php,

    /// <summary>Ruby: # comments, =begin/=end blocks, symbols, @/$ variables, strings, keywords and constants.</summary>
    Ruby,

    /// <summary>Dart: line/doc/block comments, strings and raw strings, annotations, keywords and types.</summary>
    Dart,

    /// <summary>Markdown: headings, emphasis, inline and fenced code, blockquotes, lists, links and HTML comments.</summary>
    Markdown,

    /// <summary>TOML: # comments, table headers, keys, strings (incl. multi-line), numbers and booleans.</summary>
    Toml,

    /// <summary>Dockerfile: # comments, leading instruction keywords, variables, strings and numbers.</summary>
    Dockerfile,

    /// <summary>INI: ; and # comments, [section] headers, key=value pairs, strings and numbers.</summary>
    Ini,

    /// <summary>GraphQL: # comments, block-string descriptions, keywords, types, fields, directives and variables.</summary>
    GraphQl,

    /// <summary>F#: line and nested (* *) block comments, strings, attributes, keywords and types.</summary>
    FSharp,

    /// <summary>Visual Basic .NET: case-insensitive keywords, ' and REM comments, strings, types and constants.</summary>
    VisualBasic,

    /// <summary>PowerShell: # and &lt;# #&gt; comments, $variables, strings and here-strings, word operators and cmdlets.</summary>
    PowerShell,

    /// <summary>Lua: -- and long-bracket comments/strings (multi-line), strings, numbers, keywords and builtins.</summary>
    Lua,
}
