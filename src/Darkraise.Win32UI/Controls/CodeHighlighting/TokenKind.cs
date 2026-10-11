namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Semantic category of a highlighted token. Maps to a colour via <see cref="SyntaxTheme"/>.
/// </summary>
public enum TokenKind
{
    /// <summary>Unclassified text (identifiers with no special role, stray punctuation).</summary>
    Default,

    /// <summary>Language keyword (declaration / modifier), e.g. <c>class</c>, <c>const</c>, <c>def</c>.</summary>
    Keyword,

    /// <summary>Control-flow keyword, e.g. <c>if</c>, <c>for</c>, <c>return</c>, <c>await</c>.</summary>
    ControlKeyword,

    /// <summary>Built-in or well-known type, e.g. <c>int</c>, <c>string</c>, <c>List</c>.</summary>
    Type,

    /// <summary>Identifier in a call/definition position (function or method name).</summary>
    Function,

    /// <summary>Identifier naming a builtin of the host language's runtime library - a name registered
    /// through <see cref="SyntaxTokenizers.RegisterKnownNames"/>, coloured apart from a user-defined
    /// <see cref="Function"/> so a script author can see at a glance which calls the engine provides.</summary>
    Builtin,

    /// <summary>Variable / parameter identifier.</summary>
    Variable,

    /// <summary>Object property / member / key.</summary>
    Property,

    /// <summary>Numeric literal (int, float, hex, binary).</summary>
    Number,

    /// <summary>String / character literal.</summary>
    StringLiteral,

    /// <summary>Escape sequence inside a string (e.g. <c>\n</c>).</summary>
    StringEscape,

    /// <summary>Line or block comment.</summary>
    Comment,

    /// <summary>Documentation comment (e.g. <c>///</c>, <c>/** */</c>, docstrings).</summary>
    DocComment,

    /// <summary>Operator, e.g. <c>+ - = =&gt; &amp;&amp;</c>.</summary>
    Operator,

    /// <summary>Punctuation / brackets / delimiters.</summary>
    Punctuation,

    /// <summary>Language constant, e.g. <c>true</c>, <c>false</c>, <c>null</c>, <c>None</c>.</summary>
    Constant,

    /// <summary>Markup tag name (XML/HTML element).</summary>
    Tag,

    /// <summary>Markup attribute name.</summary>
    Attribute,

    /// <summary>Preprocessor / directive, e.g. <c>#include</c>, <c>#region</c>, shebangs.</summary>
    Preprocessor,

    /// <summary>Annotation / decorator / attribute usage, e.g. <c>@Override</c>, <c>[Obsolete]</c>.</summary>
    Annotation,

    /// <summary>Regular-expression literal.</summary>
    Regex,

    /// <summary>Invalid / error token.</summary>
    Invalid,
}
