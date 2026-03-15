using System.Text;

namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Converts a raw XPath 1.0 expression string into a flat sequence of <see cref="XPathToken"/>
/// objects.
/// </summary>
/// <remarks>
/// <para>
/// The lexer implements the tokenization rules defined in the XPath 1.0 specification
/// (https://www.w3.org/TR/xpath-10/#exprlex) with the following behaviour:
/// </para>
/// <list type="bullet">
///   <item>ASCII whitespace is skipped silently between tokens.</item>
///   <item>Both single-quote (<c>'</c>) and double-quote (<c>"</c>) delimited string
///         literals are supported; the surrounding quotes are stripped from
///         <see cref="XPathToken.Value"/>.</item>
///   <item>Integer and decimal numeric literals are recognised; leading-dot forms
///         such as <c>.5</c> are also supported.</item>
///   <item>The two-character tokens <c>//</c>, <c>..</c>, <c>::</c>, <c>!=</c>,
///         <c>&lt;=</c>, and <c>&gt;=</c> are always preferred over the corresponding
///         single-character forms.</item>
///   <item>Keyword operators (<c>and</c>, <c>or</c>, <c>mod</c>, <c>div</c>) are
///         emitted as their dedicated <see cref="XPathTokenType"/> values when they
///         appear as standalone identifiers.</item>
///   <item>All source positions are zero-based character offsets within the expression
///         string.</item>
/// </list>
/// <para>
/// The lexer does not maintain state between calls to <see cref="Tokenize"/>;
/// each call resets the read position and produces the complete token list including
/// a terminal <see cref="XPathTokenType.EndOfInput"/> token.
/// </para>
/// </remarks>
internal sealed class XPathLexer
{
    // -------------------------------------------------------------------------
    // State
    // -------------------------------------------------------------------------

    private readonly string _expression;
    private int _position;

    // -------------------------------------------------------------------------
    // Construction
    // -------------------------------------------------------------------------

    /// <summary>
    /// Initializes a new <see cref="XPathLexer"/> for the given expression string.
    /// </summary>
    /// <param name="expression">
    /// The XPath expression to tokenize. Must not be <see langword="null"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="expression"/> is <see langword="null"/>.
    /// </exception>
    public XPathLexer(string expression)
    {
        if (expression is null)
            throw new ArgumentNullException(nameof(expression));

        _expression = expression;
        _position = 0;
    }

    // -------------------------------------------------------------------------
    // Public API
    // -------------------------------------------------------------------------

    /// <summary>
    /// Tokenizes the entire expression and returns all tokens as a read-only list.
    /// The last element is always an <see cref="XPathTokenType.EndOfInput"/> token.
    /// </summary>
    /// <returns>
    /// A read-only list of <see cref="XPathToken"/> values representing the
    /// lexical units of the expression.
    /// </returns>
    /// <exception cref="HtmlParseException">
    /// Thrown when the expression contains an unterminated string literal or
    /// an unexpected character that cannot begin a valid token.
    /// </exception>
    public IReadOnlyList<XPathToken> Tokenize()
    {
        _position = 0;

        var tokens = new List<XPathToken>();

        while (true)
        {
            SkipWhitespace();

            if (_position >= _expression.Length)
            {
                tokens.Add(new XPathToken(XPathTokenType.EndOfInput, string.Empty, _position));
                break;
            }

            var token = ReadNext();
            tokens.Add(token);

            if (token.Type == XPathTokenType.EndOfInput)
                break;
        }

        return tokens;
    }

    // -------------------------------------------------------------------------
    // Core dispatch
    // -------------------------------------------------------------------------

    private XPathToken ReadNext()
    {
        var tokenStart = _position;
        var ch = _expression[_position];

        return ch switch
        {
            '\'' or '"' => ReadStringLiteral(tokenStart),
            '+' => ConsumeFixed(XPathTokenType.Plus, tokenStart),
            '-' => ConsumeFixed(XPathTokenType.Minus, tokenStart),
            '|' => ConsumeFixed(XPathTokenType.Pipe, tokenStart),
            '@' => ConsumeFixed(XPathTokenType.At, tokenStart),
            '$' => ConsumeFixed(XPathTokenType.Dollar, tokenStart),
            '(' => ConsumeFixed(XPathTokenType.LeftParen, tokenStart),
            ')' => ConsumeFixed(XPathTokenType.RightParen, tokenStart),
            '[' => ConsumeFixed(XPathTokenType.LeftBracket, tokenStart),
            ']' => ConsumeFixed(XPathTokenType.RightBracket, tokenStart),
            ',' => ConsumeFixed(XPathTokenType.Comma, tokenStart),
            '=' => ConsumeFixed(XPathTokenType.Equals, tokenStart),
            '*' => ConsumeFixed(XPathTokenType.Star, tokenStart),
            '/' => ReadSlash(tokenStart),
            '.' => ReadDot(tokenStart),
            ':' => ReadDoubleColon(tokenStart),
            '!' => ReadNotEquals(tokenStart),
            '<' => ReadLessThan(tokenStart),
            '>' => ReadGreaterThan(tokenStart),
            _ when char.IsAsciiDigit(ch) => ReadNumber(tokenStart),
            _ when IsNameStartChar(ch) => ReadName(tokenStart),
            _ => throw new HtmlParseException(
                $"Unexpected character '{ch}' in XPath expression at position {tokenStart}.",
                tokenStart),
        };
    }

    // -------------------------------------------------------------------------
    // Single-character consume helper
    // -------------------------------------------------------------------------

    private XPathToken ConsumeFixed(XPathTokenType type, int tokenStart)
    {
        _position++;
        return new XPathToken(type, _expression[tokenStart].ToString(), tokenStart);
    }

    // -------------------------------------------------------------------------
    // Multi-character token readers
    // -------------------------------------------------------------------------

    private XPathToken ReadSlash(int tokenStart)
    {
        _position++;

        if (_position < _expression.Length && _expression[_position] == '/')
        {
            _position++;
            return new XPathToken(XPathTokenType.DoubleSlash, "//", tokenStart);
        }

        return new XPathToken(XPathTokenType.Slash, "/", tokenStart);
    }

    private XPathToken ReadDot(int tokenStart)
    {
        _position++;

        // ".." — parent shorthand
        if (_position < _expression.Length && _expression[_position] == '.')
        {
            _position++;
            return new XPathToken(XPathTokenType.DoubleDot, "..", tokenStart);
        }

        // Leading-dot decimal literal: ".5", ".14159", etc.
        if (_position < _expression.Length && char.IsAsciiDigit(_expression[_position]))
            return ReadDecimalFraction(tokenStart);

        return new XPathToken(XPathTokenType.Dot, ".", tokenStart);
    }

    private XPathToken ReadDoubleColon(int tokenStart)
    {
        // The colon character only forms a valid token as "::" in XPath 1.0.
        if (_position + 1 < _expression.Length && _expression[_position + 1] == ':')
        {
            _position += 2;
            return new XPathToken(XPathTokenType.DoubleColon, "::", tokenStart);
        }

        // A lone ':' is not valid in XPath 1.0 outside a QName (handled by ReadName).
        throw new HtmlParseException(
            $"Unexpected ':' in XPath expression at position {tokenStart}. Expected '::' axis separator.",
            tokenStart);
    }

    private XPathToken ReadNotEquals(int tokenStart)
    {
        // '!' is only valid as the start of '!='.
        if (_position + 1 < _expression.Length && _expression[_position + 1] == '=')
        {
            _position += 2;
            return new XPathToken(XPathTokenType.NotEquals, "!=", tokenStart);
        }

        throw new HtmlParseException(
            $"Unexpected '!' in XPath expression at position {tokenStart}. Expected '!='.",
            tokenStart);
    }

    private XPathToken ReadLessThan(int tokenStart)
    {
        _position++;

        if (_position < _expression.Length && _expression[_position] == '=')
        {
            _position++;
            return new XPathToken(XPathTokenType.LessThanOrEqual, "<=", tokenStart);
        }

        return new XPathToken(XPathTokenType.LessThan, "<", tokenStart);
    }

    private XPathToken ReadGreaterThan(int tokenStart)
    {
        _position++;

        if (_position < _expression.Length && _expression[_position] == '=')
        {
            _position++;
            return new XPathToken(XPathTokenType.GreaterThanOrEqual, ">=", tokenStart);
        }

        return new XPathToken(XPathTokenType.GreaterThan, ">", tokenStart);
    }

    // -------------------------------------------------------------------------
    // Number reading
    // -------------------------------------------------------------------------

    /// <summary>
    /// Reads an integer or decimal numeric literal starting with a digit at
    /// the current <see cref="_position"/>.
    /// </summary>
    private XPathToken ReadNumber(int tokenStart)
    {
        // Consume leading integer digits.
        while (_position < _expression.Length && char.IsAsciiDigit(_expression[_position]))
            _position++;

        // Optional decimal part.
        if (_position < _expression.Length && _expression[_position] == '.')
        {
            _position++;
            while (_position < _expression.Length && char.IsAsciiDigit(_expression[_position]))
                _position++;
        }

        var raw = _expression[tokenStart.._position];
        return new XPathToken(XPathTokenType.NumberLiteral, raw, tokenStart);
    }

    /// <summary>
    /// Reads the fractional digits of a decimal literal after a leading dot has
    /// already been consumed. <c>_position</c> is already past the dot.
    /// </summary>
    private XPathToken ReadDecimalFraction(int tokenStart)
    {
        while (_position < _expression.Length && char.IsAsciiDigit(_expression[_position]))
            _position++;

        var raw = _expression[tokenStart.._position];
        return new XPathToken(XPathTokenType.NumberLiteral, raw, tokenStart);
    }

    // -------------------------------------------------------------------------
    // String literal reading
    // -------------------------------------------------------------------------

    private XPathToken ReadStringLiteral(int tokenStart)
    {
        var delimiter = _expression[_position];
        _position++; // consume opening quote

        var content = new StringBuilder();

        while (_position < _expression.Length)
        {
            var ch = _expression[_position];

            if (ch == delimiter)
            {
                _position++; // consume closing quote
                return new XPathToken(XPathTokenType.StringLiteral, content.ToString(), tokenStart);
            }

            content.Append(ch);
            _position++;
        }

        // Reached end of expression without finding the closing quote.
        throw new HtmlParseException(
            $"Unterminated string literal in XPath expression. "
                + $"Opening {delimiter} at position {tokenStart} has no matching closing quote.",
            tokenStart);
    }

    // -------------------------------------------------------------------------
    // Name / keyword reading
    // -------------------------------------------------------------------------

    /// <summary>
    /// Reads a Name token (NCName or QName with an optional <c>prefix:</c> part).
    /// Keyword operators (<c>and</c>, <c>or</c>, <c>mod</c>, <c>div</c>) are promoted
    /// to their dedicated token types.
    /// </summary>
    private XPathToken ReadName(int tokenStart)
    {
        // Consume the local part.
        while (_position < _expression.Length && IsNameChar(_expression[_position]))
            _position++;

        // Handle QName: "prefix:localname" where ':' is followed by a name-start char.
        // A "::" axis separator must NOT be absorbed here — peek two chars ahead to ensure
        // we only consume a single colon that is truly part of a QName.
        if (
            _position < _expression.Length
            && _expression[_position] == ':'
            && _position + 1 < _expression.Length
            && _expression[_position + 1] != ':'
            && IsNameStartChar(_expression[_position + 1])
        )
        {
            _position++; // consume ':'
            while (_position < _expression.Length && IsNameChar(_expression[_position]))
                _position++;
        }

        var name = _expression[tokenStart.._position];

        // Promote keyword operators to their dedicated token types.
        var type = name switch
        {
            "and" => XPathTokenType.And,
            "or" => XPathTokenType.Or,
            "mod" => XPathTokenType.Mod,
            "div" => XPathTokenType.Div,
            _ => XPathTokenType.Name,
        };

        return new XPathToken(type, name, tokenStart);
    }

    // -------------------------------------------------------------------------
    // Whitespace
    // -------------------------------------------------------------------------

    private void SkipWhitespace()
    {
        while (_position < _expression.Length && char.IsWhiteSpace(_expression[_position]))
            _position++;
    }

    // -------------------------------------------------------------------------
    // Character classification helpers (XPath NCName rules, XML 1.0 §2.3)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="ch"/> may begin an XML Name:
    /// a letter, an underscore, or any non-ASCII Unicode letter.
    /// </summary>
    private static bool IsNameStartChar(char ch) =>
        char.IsLetter(ch) || ch == '_';

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="ch"/> may appear anywhere
    /// inside an XML Name after the first character.
    /// </summary>
    private static bool IsNameChar(char ch) =>
        char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.';
}
