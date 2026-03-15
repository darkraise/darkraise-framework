namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Identifies the kind of a single lexical unit produced by <see cref="XPathLexer"/>.
/// </summary>
internal enum XPathTokenType
{
    // -------------------------------------------------------------------------
    // Structural / punctuation
    // -------------------------------------------------------------------------

    /// <summary>Sentinel token indicating the end of the input string.</summary>
    EndOfInput,

    /// <summary><c>/</c> — path separator or absolute-path marker.</summary>
    Slash,

    /// <summary><c>//</c> — abbreviated descendant-or-self axis.</summary>
    DoubleSlash,

    /// <summary><c>.</c> — abbreviated self step.</summary>
    Dot,

    /// <summary><c>..</c> — abbreviated parent step.</summary>
    DoubleDot,

    /// <summary><c>@</c> — abbreviated attribute axis.</summary>
    At,

    /// <summary><c>(</c></summary>
    LeftParen,

    /// <summary><c>)</c></summary>
    RightParen,

    /// <summary><c>[</c> — opens a predicate.</summary>
    LeftBracket,

    /// <summary><c>]</c> — closes a predicate.</summary>
    RightBracket,

    /// <summary><c>,</c> — function argument separator.</summary>
    Comma,

    /// <summary><c>::</c> — axis specifier separator.</summary>
    DoubleColon,

    /// <summary><c>|</c> — union operator.</summary>
    Pipe,

    /// <summary><c>$</c> — variable reference prefix.</summary>
    Dollar,

    // -------------------------------------------------------------------------
    // Arithmetic operators
    // -------------------------------------------------------------------------

    /// <summary><c>+</c></summary>
    Plus,

    /// <summary><c>-</c></summary>
    Minus,

    /// <summary><c>*</c> — multiply operator or wildcard name-test (context-sensitive).</summary>
    Star,

    // -------------------------------------------------------------------------
    // Comparison operators
    // -------------------------------------------------------------------------

    /// <summary><c>=</c></summary>
    Equals,

    /// <summary><c>!=</c></summary>
    NotEquals,

    /// <summary><c>&lt;</c></summary>
    LessThan,

    /// <summary><c>&lt;=</c></summary>
    LessThanOrEqual,

    /// <summary><c>&gt;</c></summary>
    GreaterThan,

    /// <summary><c>&gt;=</c></summary>
    GreaterThanOrEqual,

    // -------------------------------------------------------------------------
    // Literals
    // -------------------------------------------------------------------------

    /// <summary>A quoted string literal, e.g. <c>'hello'</c> or <c>"world"</c>.</summary>
    StringLiteral,

    /// <summary>A numeric literal, e.g. <c>42</c> or <c>3.14</c>.</summary>
    NumberLiteral,

    // -------------------------------------------------------------------------
    // Names and keywords
    // -------------------------------------------------------------------------

    /// <summary>
    /// A bare NCName or QName, e.g. <c>div</c>, <c>foo:bar</c>.
    /// Contextually disambiguated as an axis name, function name, or node-test name by the parser.
    /// </summary>
    Name,

    /// <summary>The keyword <c>and</c>.</summary>
    And,

    /// <summary>The keyword <c>or</c>.</summary>
    Or,

    /// <summary>The keyword <c>mod</c>.</summary>
    Mod,

    /// <summary>The keyword <c>div</c>.</summary>
    Div,
}
