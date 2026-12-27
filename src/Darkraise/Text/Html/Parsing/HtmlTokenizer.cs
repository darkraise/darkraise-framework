using System.Buffers;
using System.Text;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Text.Html.Parsing;

/// <summary>How the tokenizer reads what follows, as the element says that is open.</summary>
internal enum HtmlTextKind
{
    /// <summary>Tags, comments and references.</summary>
    Data,

    /// <summary>Text with references, up to the end of its element (title, textarea).</summary>
    Escapable,

    /// <summary>Text as it is, up to the end of its element (style and others).</summary>
    Raw,

    /// <summary>As <see cref="Raw"/>, with the rules for comments in scripts.</summary>
    Script,

    /// <summary>Text to the end of the input.</summary>
    Plain,
}

/// <summary>
/// Splits HTML into tokens by the rules of the HTML standard (§13.2.5), whose errors all have a meaning: nothing throws.
/// </summary>
/// <remarks>
/// What comes after some tags depends on where they stand in the tree, so the tree builder sets <see cref="TextKind"/>
/// and <see cref="AllowsCData"/> between two tokens.
/// </remarks>
internal sealed class HtmlTokenizer
{
    private static readonly SearchValues<char> s_textStops = SearchValues.Create("<&");
    private static readonly SearchValues<char> s_nameEnds = SearchValues.Create("\t\n\f\r />");
    private static readonly SearchValues<char> s_attributeNameEnds = SearchValues.Create("\t\n\f\r />=");
    private static readonly SearchValues<char> s_plainValueStops = SearchValues.Create("\t\n\f\r >&\0");

    private static readonly SearchValues<char> s_doctypeNameEnds = SearchValues.Create("\t\n\f\r >");
    private static readonly Dictionary<string, string> s_noAttributes = [];

    private readonly string _source;
    private readonly HtmlParserOptions _options;
    private readonly CancellationToken _cancellationToken;
    private readonly StringBuilder _text = new();
    private int _position;
    private string _lastStartTag = "";

    // Where the last place asked for was: places are asked for from the beginning to the end.
    private int _located;
    private int _line = 1;
    private int _lineStart;

    internal HtmlTokenizer(string source, HtmlParserOptions? options = null, CancellationToken cancellationToken = default)
    {
        _options = options ?? new HtmlParserOptions();
        _cancellationToken = cancellationToken;
        if (source.Length > _options.MaxInputLength)
        {
            source = source[.._options.MaxInputLength];
            LimitsHit |= HtmlParseLimits.InputLength;
        }

        _source = source.Contains('\r') ? source.Replace("\r\n", "\n").Replace('\r', '\n') : source;
    }

    internal int Length => _source.Length;

    internal HtmlParseLimits LimitsHit { get; private set; }

    /// <summary>How the next token is read. An end tag that fits brings back <see cref="HtmlTextKind.Data"/>.</summary>
    internal HtmlTextKind TextKind { get; set; }

    /// <summary>Whether <c>&lt;![CDATA[</c> begins text, as within SVG and MathML, and not a comment.</summary>
    internal bool AllowsCData { get; set; }

    /// <summary>Gives the tokens up to and with that of the end.</summary>
    internal IEnumerable<HtmlToken> Tokenize()
    {
        while (true)
        {
            HtmlToken token = Read();
            yield return token;
            if (token.Type == TokenType.EndOfFile)
                yield break;
        }
    }

    private HtmlToken Read()
    {
        while (true)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            int start = _position;
            if (ReadText() is { Length: > 0 } text)
            {
                if (_options.TrimWhitespace)
                    text = text.Trim();
                if (text.Length == 0)
                    continue;
                (int line, int column) = Locate(start);
                return new TextToken(text) { Line = line, Column = column };
            }

            if (_position == _source.Length)
            {
                (int line, int column) = Locate(_position);
                return new EndOfFileToken { Line = line, Column = column };
            }

            // A tag that the input ends in is none.
            if (ReadMarkup() is { } token)
                return token;
        }
    }

    // -------------------------------------------------------------------------
    // Text
    // -------------------------------------------------------------------------

    private string ReadText()
    {
        switch (TextKind)
        {
            case HtmlTextKind.Data:
                return ReadData();
            case HtmlTextKind.Escapable:
                return ReadEscapable(FindEndTag());
            default:
                int end = TextKind switch
                {
                    HtmlTextKind.Plain => _source.Length,
                    HtmlTextKind.Script => FindScriptEnd(),
                    _ => FindEndTag(),
                };
                string text = _source[_position..end].Replace('\0', '\uFFFD');
                _position = end;
                return text;
        }
    }

    private string ReadData()
    {
        int start = _position;
        _text.Clear();
        while (_position < _source.Length)
        {
            int length = _source.AsSpan(_position).IndexOfAny(s_textStops);
            int stop = length < 0 ? _source.Length : _position + length;
            if (_text.Length == 0 && start == _position && (stop == _source.Length || IsMarkup(stop)))
            {
                _position = stop;
                return _source[start..stop];
            }

            _text.Append(_source, _position, stop - _position);
            _position = stop;
            if (stop == _source.Length)
                break;
            if (_source[stop] == '&')
            {
                _cancellationToken.ThrowIfCancellationRequested();
                _position++;
                ReadReference(_text, isInAttribute: false);
            }
            else if (IsMarkup(stop))
                break;
            else if (At(stop + 1) == '/' && At(stop + 2) == '>')
                _position += 3; // An end tag without a name is nothing at all.
            else
            {
                _text.Append('<');
                _position++;
            }
        }

        return _text.ToString();
    }

    // Whether the character less-than at a place begins a tag or a comment.
    private bool IsMarkup(int at)
    {
        if (_source[at] != '<')
            return false;
        char next = At(at + 1);
        return next is '!' or '?'
            || char.IsAsciiLetter(next)
            || (next == '/' && at + 2 < _source.Length && _source[at + 2] != '>');
    }

    private string ReadEscapable(int end)
    {
        _text.Clear();
        while (_position < end)
        {
            int length = _source.AsSpan(_position, end - _position).IndexOf('&');
            int stop = length < 0 ? end : _position + length;
            _text.Append(_source, _position, stop - _position);
            _position = stop;
            if (stop == end)
                break;
            _cancellationToken.ThrowIfCancellationRequested();
            _position++;
            ReadReference(_text, isInAttribute: false);
        }

        return _text.Replace('\0', '\uFFFD').ToString();
    }

    // Text that did not begin with a tag, as when an element's inner HTML is set, does not end with one.
    private int FindEndTag()
    {
        if (_lastStartTag.Length == 0)
            return _source.Length;
        for (int at = _position; ; at++)
        {
            at = _source.IndexOf("</", at, StringComparison.Ordinal);
            if (at < 0)
                return _source.Length;
            if (IsTagAt(at + 2, _lastStartTag))
                return at;
        }
    }

    // A script within a comment may hold a script of its own (§13.2.5.15 and those after it).
    /// <summary>Whether a script element with some text ends where the text does.</summary>
    internal static bool IsWholeScript(string content)
    {
        const string End = "</script>";
        var tokenizer = new HtmlTokenizer(content + End) { _lastStartTag = "script" };
        return tokenizer.FindScriptEnd() == tokenizer.Length - End.Length;
    }

    private int FindScriptEnd()
    {
        if (_lastStartTag != "script")
            return _source.Length;
        bool isComment = false,
            isNested = false;
        for (int at = _position; at < _source.Length; at++)
        {
            int next = isComment ? _source.AsSpan(at).IndexOfAny('<', '-') : _source.AsSpan(at).IndexOf('<');
            if (next < 0)
                break;
            at += next;
            if (_source[at] == '-')
            {
                int dashes = at;
                while (At(dashes) == '-')
                    dashes++;
                if (dashes - at > 1 && At(dashes) == '>')
                    isComment = isNested = false;
                at = dashes - 1;
            }
            else if (At(at + 1) == '/' && IsTagAt(at + 2, "script"))
            {
                if (!isNested)
                    return at;
                isNested = false;
            }
            else if (isComment && IsTagAt(at + 1, "script"))
                isNested = true;
            else if (!isComment && StartsWith(at, "<!--"))
            {
                isComment = true;
                at++; // The dashes may be those of the end already.
            }
        }

        return _source.Length;
    }

    private bool IsTagAt(int at, string name) =>
        at + name.Length < _source.Length
        && _source.AsSpan(at, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase)
        && s_nameEnds.Contains(_source[at + name.Length]);

    // -------------------------------------------------------------------------
    // Tags and what else is in angle brackets
    // -------------------------------------------------------------------------

    private HtmlToken? ReadMarkup()
    {
        (int line, int column) = Locate(_position);
        char next = At(_position + 1);
        if (char.IsAsciiLetter(next))
        {
            _position++;
            return ReadTag(isEndTag: false, line, column);
        }

        if (next == '/' && char.IsAsciiLetter(At(_position + 2)))
        {
            _position += 2;
            return ReadTag(isEndTag: true, line, column);
        }

        if (next == '!')
        {
            if (StartsWith(_position + 2, "--"))
            {
                _position += 4;
                return new CommentToken(ReadComment()) { Line = line, Column = column };
            }

            if (_source.AsSpan(_position + 2).StartsWith("DOCTYPE", StringComparison.OrdinalIgnoreCase))
            {
                _position += 9;
                return ReadDoctype(line, column);
            }

            if (AllowsCData && StartsWith(_position + 2, "[CDATA["))
            {
                _position += 9;
                string text = ReadUntil("]]>");
                return text.Length == 0 ? null : new TextToken(text) { Line = line, Column = column + 9 };
            }
        }

        // What it is not known to be is a comment; that of a processing instruction keeps the question mark.
        _position += next == '?' ? 1 : 2;
        return new CommentToken(ReadUntil(">").Replace('\0', '\uFFFD')) { Line = line, Column = column };
    }

    private string ReadUntil(string end)
    {
        int stop = _source.IndexOf(end, _position, StringComparison.Ordinal);
        string text = stop < 0 ? _source[_position..] : _source[_position..stop];
        _position = stop < 0 ? _source.Length : stop + end.Length;
        return text;
    }

    private string ReadComment()
    {
        if (At(_position) == '>' || StartsWith(_position, "->"))
        {
            _position += At(_position) == '>' ? 1 : 2;
            return "";
        }

        for (int at = _position; ; at++)
        {
            at = _source.IndexOf("--", at, StringComparison.Ordinal);
            if (at < 0)
                break;
            int end = At(at + 2) == '!' ? at + 3 : at + 2;
            if (At(end) != '>')
                continue;
            string comment = _source[_position..at];
            _position = end + 1;
            return comment.Replace('\0', '\uFFFD');
        }

        // The input ends in it: so much of the comment's end as is there is not in it.
        ReadOnlySpan<char> rest = _source.AsSpan(_position);
        _position = _source.Length;
        rest =
            rest.EndsWith("--!") ? rest[..^3]
            : rest.EndsWith("--") ? rest[..^2]
            : rest.EndsWith("-") ? rest[..^1]
            : rest;
        return rest.ToString().Replace('\0', '\uFFFD');
    }

    private HtmlToken? ReadTag(bool isEndTag, int line, int column)
    {
        string name = ReadName(s_nameEnds);
        Dictionary<string, string>? attributes = null;
        while (true)
        {
            SkipWhitespace();
            if (_position == _source.Length)
                return null;
            char next = _source[_position];
            if (next == '>' || (next == '/' && At(_position + 1) == '>'))
                break;
            if (next == '/')
                _position++;
            else if (!ReadAttribute(ref attributes))
                return null;
        }

        bool isSelfClosing = _source[_position] == '/';
        _position += isSelfClosing ? 2 : 1;
        if (isEndTag)
        {
            TextKind = HtmlTextKind.Data;
            return new EndTagToken(name) { Line = line, Column = column };
        }

        _lastStartTag = name;
        return new StartTagToken(name, attributes ?? s_noAttributes, isSelfClosing) { Line = line, Column = column };
    }

    // Gives false when the input ends in it.
    private bool ReadAttribute(ref Dictionary<string, string>? attributes)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        string name = _source[_position] == '=' ? "=" : "";
        _position += name.Length;
        name += ReadName(s_attributeNameEnds);
        SkipWhitespace();
        string value = "";
        if (At(_position) == '=')
        {
            _position++;
            SkipWhitespace();
            if (ReadValue() is not { } read)
                return false;
            value = read;
        }

        if (_position == _source.Length)
            return false;
        attributes ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (attributes.Count < _options.MaxAttributesPerElement)
            attributes.TryAdd(name, value);
        else
            LimitsHit |= HtmlParseLimits.Attributes;
        return true;
    }

    private string? ReadValue()
    {
        char quote = At(_position);
        if (quote == '>')
            return "";
        if (quote is not ('"' or '\''))
            return ReadPlainValue();
        _position++;
        int end = _source.IndexOf(quote, _position);
        if (end < 0)
        {
            _position = _source.Length;
            return null;
        }

        ReadOnlySpan<char> value = _source.AsSpan(_position, end - _position);
        if (!value.ContainsAny('&', '\0'))
        {
            _position = end + 1;
            return value.ToString();
        }

        _text.Clear();
        while (_position < end)
        {
            char next = _source[_position++];
            if (next == '&')
                ReadReference(_text, isInAttribute: true);
            else
                _text.Append(next == '\0' ? '\uFFFD' : next);
        }

        _position = end + 1;
        return _text.ToString();
    }

    private string ReadPlainValue()
    {
        _text.Clear();
        while (true)
        {
            int length = _source.AsSpan(_position).IndexOfAny(s_plainValueStops);
            int stop = length < 0 ? _source.Length : _position + length;
            _text.Append(_source, _position, stop - _position);
            _position = stop;
            if (stop == _source.Length || _source[stop] is not ('&' or '\0'))
                return _text.ToString();
            _position++;
            if (_source[stop] == '&')
                ReadReference(_text, isInAttribute: true);
            else
                _text.Append('\uFFFD');
        }
    }

    private string ReadName(SearchValues<char> ends)
    {
        int length = _source.AsSpan(_position).IndexOfAny(ends);
        ReadOnlySpan<char> name = _source.AsSpan(_position, length < 0 ? _source.Length - _position : length);
        _position += name.Length;
        return Lower(name);
    }

    private static string Lower(ReadOnlySpan<char> name) =>
        !name.ContainsAnyInRange('A', 'Z') && !name.Contains('\0')
            ? name.ToString()
            : string.Create(
                name.Length,
                name,
                static (letters, source) =>
                {
                    for (int i = 0; i < letters.Length; i++)
                        letters[i] =
                            source[i] == '\0' ? '\uFFFD'
                            : char.IsAsciiLetterUpper(source[i]) ? (char)(source[i] | 0x20)
                            : source[i];
                }
            );

    // -------------------------------------------------------------------------
    // The document type
    // -------------------------------------------------------------------------

    private DoctypeToken ReadDoctype(int line, int column)
    {
        string? publicId = null,
            systemId = null;
        SkipWhitespace();
        string? name = ReadName(s_doctypeNameEnds) is { Length: > 0 } read ? read : null;
        SkipWhitespace();
        bool isPublic = _source.AsSpan(_position).StartsWith("PUBLIC", StringComparison.OrdinalIgnoreCase),
            isSystem = _source.AsSpan(_position).StartsWith("SYSTEM", StringComparison.OrdinalIgnoreCase);
        bool isRight = name is not null;
        if (isRight && (isPublic || isSystem))
        {
            _position += 6;
            if (isPublic)
                isRight = TryReadIdentifier(out publicId);
            if (isRight)
                isRight = TryReadIdentifier(out systemId) || (isPublic && systemId is null && At(_position) == '>');
        }
        else if (At(_position) != '>')
            isRight = false;

        // What else is before its end does not count.
        SkipWhitespace();
        isRight &= _position < _source.Length;
        int end = _source.IndexOf('>', _position);
        _position = end < 0 ? _source.Length : end + 1;
        return new DoctypeToken(name, publicId, systemId, !isRight) { Line = line, Column = column };
    }

    // One that ends too early is still given.
    private bool TryReadIdentifier(out string? identifier)
    {
        identifier = null;
        SkipWhitespace();
        char quote = At(_position);
        if (quote is not ('"' or '\''))
            return false;
        _position++;
        int end = _source.AsSpan(_position).IndexOfAny(quote, '>');
        end = end < 0 ? _source.Length : _position + end;
        identifier = _source[_position..end].Replace('\0', '\uFFFD');
        bool isWhole = At(end) == quote;
        _position = isWhole ? end + 1 : end;
        return isWhole;
    }

    // -------------------------------------------------------------------------
    // Character references
    // -------------------------------------------------------------------------

    // Reads on after the ampersand; what is no reference is left there.
    private void ReadReference(StringBuilder output, bool isInAttribute)
    {
        if (At(_position) == '#')
        {
            ReadNumber(output);
            return;
        }

        int length = 0;
        while (length < HtmlEntities.LongestName && char.IsAsciiLetterOrDigit(At(_position + length)))
            length++;
        string name = _source.Substring(_position, length);
        if (At(_position + length) == ';' && HtmlEntities.All.TryGetValue(name, out string? characters))
        {
            output.Append(characters);
            _position += length + 1;
            return;
        }

        // Without its semicolon the longest name counts that the letters begin with.
        for (int known = Math.Min(length, HtmlEntities.LongestOpenName); known > 1; known--)
        {
            if (!HtmlEntities.Open.Contains(name[..known]))
                continue;
            char next = At(_position + known);
            if (isInAttribute && (next == '=' || char.IsAsciiLetterOrDigit(next)))
                break;
            output.Append(HtmlEntities.All[name[..known]]);
            _position += known;
            return;
        }

        output.Append('&');
    }

    private void ReadNumber(StringBuilder output)
    {
        bool isHex = At(_position + 1) is 'x' or 'X';
        int start = _position + (isHex ? 2 : 1),
            at = start,
            number = 0;
        for (; isHex ? char.IsAsciiHexDigit(At(at)) : char.IsAsciiDigit(At(at)); at++)
        {
            // Any number beyond the last character is as good as another.
            int digit = _source[at] <= '9' ? _source[at] - '0' : (_source[at] | 0x20) - 'a' + 10;
            number = Math.Min((number * (isHex ? 16 : 10)) + digit, 0x110000);
        }

        if (at == start)
        {
            output.Append('&');
            return;
        }

        _position = At(at) == ';' ? at + 1 : at;
        if (number is >= 0x80 and <= 0x9F && WindowsCharacters[number - 0x80] is not '\0' and var character)
            number = character;
        output.Append(Rune.IsValid(number) && number != 0 ? new Rune(number).ToString() : "\uFFFD");
    }

    // Numbers of control characters mean those that Windows has in their place (§13.2.5.80).
    private const string WindowsCharacters =
        "\u20AC\0\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\0\u017D\0"
        + "\0\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\0\u017E\u0178";

    // -------------------------------------------------------------------------
    // The input
    // -------------------------------------------------------------------------

    private char At(int position) => position < _source.Length ? _source[position] : '\0';

    private bool StartsWith(int position, string text) =>
        position <= _source.Length && _source.AsSpan(position).StartsWith(text, StringComparison.Ordinal);

    private void SkipWhitespace()
    {
        while (_position < _source.Length && _source[_position] is ' ' or '\t' or '\n' or '\f')
            _position++;
    }

    private (int Line, int Column) Locate(int position)
    {
        ReadOnlySpan<char> passed = _source.AsSpan(_located, position - _located);
        int lines = passed.Count('\n');
        if (lines > 0)
        {
            _line += lines;
            _lineStart = _located + passed.LastIndexOf('\n') + 1;
        }

        _located = position;
        return (_line, position - _lineStart + 1);
    }
}

/// <summary>A synthetic end-of-file token emitted once by <see cref="HtmlTokenizer"/> after all input has been consumed.</summary>
internal sealed class EndOfFileToken : HtmlToken
{
    /// <inheritdoc />
    public override TokenType Type => TokenType.EndOfFile;
}
