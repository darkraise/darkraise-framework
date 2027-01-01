namespace Darkraise.Css;

/// <summary>The token types of CSS Syntax Level 3.</summary>
public enum CssTokenKind
{
    /// <summary>An identifier, such as <c>red</c> or <c>--accent</c>.</summary>
    Ident,

    /// <summary>
    /// A function name with its opening parenthesis. Only the tokenizer produces it: in a component value it starts a
    /// <see cref="CssFunction"/>.
    /// </summary>
    Function,

    /// <summary>An at-keyword such as <c>@media</c>; <see cref="CssToken.Value"/> holds the name without the at sign.</summary>
    AtKeyword,

    /// <summary>A hash such as <c>#fff</c> or <c>#main</c>; see <see cref="CssToken.IsIdHash"/>.</summary>
    Hash,

    /// <summary>A quoted string; <see cref="CssToken.Value"/> holds it without quotes, escapes resolved.</summary>
    String,

    /// <summary>A string broken by a newline.</summary>
    BadString,

    /// <summary>An unquoted <c>url(…)</c>; <see cref="CssToken.Value"/> holds the address.</summary>
    Url,

    /// <summary>An unquoted <c>url(…)</c> holding a character it may not hold.</summary>
    BadUrl,

    /// <summary>Any other single character; <see cref="CssToken.Value"/> holds it.</summary>
    Delim,

    /// <summary>A number with no unit.</summary>
    Number,

    /// <summary>A number followed by a percent sign.</summary>
    Percentage,

    /// <summary>A number followed by a unit, such as <c>12px</c>.</summary>
    Dimension,

    /// <summary>A run of spaces, tabs and newlines.</summary>
    Whitespace,

    /// <summary><c>&lt;!--</c>.</summary>
    Cdo,

    /// <summary><c>--&gt;</c>.</summary>
    Cdc,

    /// <summary>A colon.</summary>
    Colon,

    /// <summary>A semicolon.</summary>
    Semicolon,

    /// <summary>A comma.</summary>
    Comma,

    /// <summary>
    /// <c>[</c>. Only the tokenizer produces it: in a component value it starts a <see cref="CssSimpleBlock"/>.
    /// </summary>
    OpenBracket,

    /// <summary><c>]</c> that closes no block.</summary>
    CloseBracket,

    /// <summary>
    /// <c>(</c>. Only the tokenizer produces it: in a component value it starts a <see cref="CssSimpleBlock"/>.
    /// </summary>
    OpenParenthesis,

    /// <summary><c>)</c> that closes no block.</summary>
    CloseParenthesis,

    /// <summary>
    /// <c>{</c>. Only the tokenizer produces it: in a component value it starts a <see cref="CssSimpleBlock"/>.
    /// </summary>
    OpenBrace,

    /// <summary><c>}</c> that closes no block.</summary>
    CloseBrace,

    /// <summary>
    /// A range of characters, such as <c>U+0-7F</c>, in the value of <c>unicode-range</c>; <see cref="CssToken.Value"/> is its
    /// text.
    /// </summary>
    UnicodeRange,
}
