namespace Darkraise.Text.Html.Parsing.Tokens;

/// <summary>
/// Identifies the kind of lexical unit produced by the HTML tokenizer.
/// </summary>
public enum TokenType
{
    /// <summary>An opening tag, e.g. <c>&lt;div class="foo"&gt;</c>.</summary>
    StartTag,

    /// <summary>A closing tag, e.g. <c>&lt;/div&gt;</c>.</summary>
    EndTag,

    /// <summary>Raw character data between tags.</summary>
    Text,

    /// <summary>An HTML comment, e.g. <c>&lt;!-- note --&gt;</c>.</summary>
    Comment,

    /// <summary>A DOCTYPE declaration, e.g. <c>&lt;!DOCTYPE html&gt;</c>.</summary>
    Doctype,

    /// <summary>A sentinel token indicating the end of the input stream.</summary>
    EndOfFile,
}

/// <summary>
/// Base class for all tokens produced by the HTML tokenizer.
/// Every token records its <see cref="Type"/> and the source position at which it begins.
/// </summary>
public abstract class HtmlToken
{
    /// <summary>
    /// Gets the type of this token.
    /// </summary>
    public abstract TokenType Type { get; }

    /// <summary>
    /// Gets the one-based line number in the source at which this token starts.
    /// </summary>
    public int Line { get; init; }

    /// <summary>
    /// Gets the one-based column number in the source at which this token starts.
    /// </summary>
    public int Column { get; init; }
}
