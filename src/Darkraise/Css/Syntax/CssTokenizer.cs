using System.Globalization;
using System.Text;

namespace Darkraise.Css.Syntax;

/// <summary>The tokenizer of CSS Syntax Level 3 (§4), over the whole sheet at once so the parser can go back.</summary>
internal sealed class CssTokenizer
{
    private const int CancellationInterval = 4096;
    private const char End = '\0';

    private readonly string _text;
    private readonly CancellationToken _cancellationToken;
    private int _pos;

    // Inside the value of a unicode-range: only there `U+a` is no selector.
    private bool _readsRanges;

    private CssTokenizer(string text, CancellationToken cancellationToken)
    {
        _text = text;
        _cancellationToken = cancellationToken;
    }

    // A budget it does not fit in ends it early.
    internal static CssTokenStream Tokenize(string css, CancellationToken cancellationToken, CssBudget? budget = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string text = Preprocess(css);
        var tokenizer = new CssTokenizer(text, cancellationToken);
        var tokens = new List<CssToken>();
        var offsets = new List<int>();
        tokenizer.Run(tokens, offsets, budget);
        return new CssTokenStream(tokens, offsets, LineStarts(text));
    }

    // §3.3: newlines become LF, NUL and lone surrogates U+FFFD. After it no NUL is left, so End marks the end of input.
    internal static string Preprocess(string input)
    {
        int first = 0;
        while (first < input.Length && !NeedsPreprocessing(input, first))
            first++;
        if (first == input.Length)
            return input;

        var builder = new StringBuilder(input.Length);
        builder.Append(input, 0, first);
        for (int i = first; i < input.Length; i++)
        {
            char c = input[i];
            switch (c)
            {
                case '\r':
                    builder.Append('\n');
                    if (i + 1 < input.Length && input[i + 1] == '\n')
                        i++;
                    break;
                case '\f':
                    builder.Append('\n');
                    break;
                case End:
                    builder.Append('\uFFFD');
                    break;
                default:
                    if (char.IsHighSurrogate(c) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1]))
                    {
                        builder.Append(c).Append(input[i + 1]);
                        i++;
                    }
                    else
                    {
                        builder.Append(char.IsSurrogate(c) ? '\uFFFD' : c);
                    }
                    break;
            }
        }
        return builder.ToString();
    }

    private static bool NeedsPreprocessing(string input, int i)
    {
        char c = input[i];
        if (c is '\r' or '\f' or End)
            return true;
        if (!char.IsSurrogate(c))
            return false;
        return !(char.IsHighSurrogate(c) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1]))
            && !(char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(input[i - 1]));
    }

    private static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = text.IndexOf('\n'); i >= 0; i = text.IndexOf('\n', i + 1))
            starts.Add(i + 1);
        return [.. starts];
    }

    private void Run(List<CssToken> tokens, List<int> offsets, CssBudget? budget)
    {
        int count = 0;
        while (_pos < _text.Length)
        {
            if (++count % CancellationInterval == 0)
                _cancellationToken.ThrowIfCancellationRequested();
            if (Current == '/' && At(1) == '*')
            {
                int close = _text.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                _pos = close < 0 ? _text.Length : close + 2;
                continue;
            }
            int start = _pos;
            CssToken token = _readsRanges && ConsumeRange() is { } range ? range : Consume();
            if (token.Kind == CssTokenKind.Colon)
                _readsRanges = IsRangeName(tokens);
            else if (token.Kind is CssTokenKind.Semicolon or CssTokenKind.OpenBrace or CssTokenKind.CloseBrace)
                _readsRanges = false;
            if (budget?.Take(token) == false)
                return;
            tokens.Add(token);
            offsets.Add(start);
        }
    }

    private static bool IsRangeName(List<CssToken> tokens)
    {
        int last = tokens.Count - 1;
        if (last >= 0 && tokens[last].Kind == CssTokenKind.Whitespace)
            last--;
        return last >= 0
            && tokens[last] is { Kind: CssTokenKind.Ident } name
            && name.Value.Equals("unicode-range", StringComparison.OrdinalIgnoreCase);
    }

    // §4.3.14: U+ and one to six digits, the last of which may be question marks, or two numbers with a hyphen between them.
    private CssToken? ConsumeRange()
    {
        if (Current is not ('u' or 'U') || At(1) != '+' || !(char.IsAsciiHexDigit(At(2)) || At(2) == '?'))
            return null;
        _pos += 2;
        (int start, int digits) = ConsumeHex(0);
        int end = start;
        int wild = 0;
        for (; digits + wild < MostDigits && Current == '?'; wild++)
        {
            (start, end) = (start << 4, (end << 4) | 0xF);
            _pos++;
        }
        if (wild == 0 && Current == '-' && char.IsAsciiHexDigit(At(1)))
        {
            _pos++;
            (end, _) = ConsumeHex(0);
        }
        return CssToken.UnicodeRange(start, end);
    }

    private const int MostDigits = 6;

    private (int Value, int Digits) ConsumeHex(int value)
    {
        int digits = 0;
        for (; digits < MostDigits && char.IsAsciiHexDigit(Current); digits++, _pos++)
            value = (value << 4) | Convert.ToInt32(Current.ToString(), 16);
        return (value, digits);
    }

    private char Current => _pos < _text.Length ? _text[_pos] : End;

    private char At(int offset) => _pos + offset < _text.Length ? _text[_pos + offset] : End;

    private CssToken Consume()
    {
        char c = Current;
        switch (c)
        {
            case ' ' or '\t' or '\n':
                while (IsWhitespace(Current))
                    _pos++;
                return CssToken.Whitespace;
            case '"' or '\'':
                return ConsumeString(c);
            case '#':
                if (IsIdentCodePoint(At(1)) || IsValidEscape(At(1), At(2)))
                {
                    _pos++;
                    bool isId = StartsIdentSequence(Current, At(1), At(2));
                    return CssToken.Hash(ConsumeIdentSequence(), isId);
                }
                return Delim();
            case '(':
                _pos++;
                return CssToken.OpenParenthesis;
            case ')':
                _pos++;
                return CssToken.CloseParenthesis;
            case '[':
                _pos++;
                return CssToken.OpenBracket;
            case ']':
                _pos++;
                return CssToken.CloseBracket;
            case '{':
                _pos++;
                return CssToken.OpenBrace;
            case '}':
                _pos++;
                return CssToken.CloseBrace;
            case ',':
                _pos++;
                return CssToken.Comma;
            case ':':
                _pos++;
                return CssToken.Colon;
            case ';':
                _pos++;
                return CssToken.Semicolon;
            case '+' or '.':
                return StartsNumber(c, At(1), At(2)) ? ConsumeNumeric() : Delim();
            case '-':
                if (StartsNumber(c, At(1), At(2)))
                    return ConsumeNumeric();
                if (At(1) == '-' && At(2) == '>')
                {
                    _pos += 3;
                    return CssToken.Cdc;
                }
                return StartsIdentSequence(c, At(1), At(2)) ? ConsumeIdentLike() : Delim();
            case '<':
                if (At(1) == '!' && At(2) == '-' && At(3) == '-')
                {
                    _pos += 4;
                    return CssToken.Cdo;
                }
                return Delim();
            case '@':
                if (StartsIdentSequence(At(1), At(2), At(3)))
                {
                    _pos++;
                    return CssToken.AtKeyword(ConsumeIdentSequence());
                }
                return Delim();
            case '\\':
                return IsValidEscape(c, At(1)) ? ConsumeIdentLike() : Delim();
            default:
                if (char.IsAsciiDigit(c))
                    return ConsumeNumeric();
                return IsIdentStart(c) ? ConsumeIdentLike() : Delim();
        }
    }

    private CssToken Delim()
    {
        char c = _text[_pos++];
        return CssToken.Delim(c.ToString());
    }

    // §4.3.5.
    private CssToken ConsumeString(char quote)
    {
        _pos++;
        var builder = new StringBuilder();
        while (true)
        {
            if (_pos >= _text.Length)
                return CssToken.String(builder.ToString());
            char c = _text[_pos];
            if (c == quote)
            {
                _pos++;
                return CssToken.String(builder.ToString());
            }
            if (c == '\n')
                return CssToken.BadString;
            if (c == '\\')
            {
                if (_pos + 1 >= _text.Length)
                {
                    _pos++;
                    continue;
                }
                if (_text[_pos + 1] == '\n')
                {
                    _pos += 2;
                    continue;
                }
                _pos++;
                AppendCodePoint(builder, ConsumeEscapedCodePoint());
                continue;
            }
            int run = _pos;
            while (_pos < _text.Length && _text[_pos] != quote && _text[_pos] != '\n' && _text[_pos] != '\\')
                _pos++;
            builder.Append(_text, run, _pos - run);
        }
    }

    // §4.3.4.
    private CssToken ConsumeNumeric()
    {
        bool signed = Current is '+' or '-';
        (double value, bool isInteger) = ConsumeNumber();
        if (StartsIdentSequence(Current, At(1), At(2)))
            return CssToken.Dimension(value, isInteger, ConsumeIdentSequence(), signed);
        if (Current == '%')
        {
            _pos++;
            return CssToken.Percentage(value, isInteger);
        }
        return CssToken.Number(value, isInteger, signed);
    }

    // §4.3.12.
    private (double Value, bool IsInteger) ConsumeNumber()
    {
        int start = _pos;
        bool isInteger = true;
        if (Current is '+' or '-')
            _pos++;
        while (char.IsAsciiDigit(Current))
            _pos++;
        if (Current == '.' && char.IsAsciiDigit(At(1)))
        {
            isInteger = false;
            _pos += 2;
            while (char.IsAsciiDigit(Current))
                _pos++;
        }
        if (Current is 'e' or 'E')
        {
            int skip =
                char.IsAsciiDigit(At(1)) ? 2
                : At(1) is '+' or '-' && char.IsAsciiDigit(At(2)) ? 3
                : 0;
            if (skip > 0)
            {
                isInteger = false;
                _pos += skip;
                while (char.IsAsciiDigit(Current))
                    _pos++;
            }
        }
        double value = double.Parse(_text.AsSpan(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        return (value, isInteger);
    }

    // §4.3.3.
    private CssToken ConsumeIdentLike()
    {
        string name = ConsumeIdentSequence();
        if (Current != '(')
            return CssToken.Ident(name);
        _pos++;
        if (!name.Equals("url", StringComparison.OrdinalIgnoreCase))
            return CssToken.Function(name);
        while (IsWhitespace(Current) && IsWhitespace(At(1)))
            _pos++;
        if (Current is '"' or '\'' || (IsWhitespace(Current) && At(1) is '"' or '\''))
            return CssToken.Function(name);
        return ConsumeUrl();
    }

    // §4.3.6.
    private CssToken ConsumeUrl()
    {
        var builder = new StringBuilder();
        while (IsWhitespace(Current))
            _pos++;
        while (true)
        {
            if (_pos >= _text.Length)
                return CssToken.Url(builder.ToString());
            char c = _text[_pos];
            if (c == ')')
            {
                _pos++;
                return CssToken.Url(builder.ToString());
            }
            if (IsWhitespace(c))
            {
                while (IsWhitespace(Current))
                    _pos++;
                if (_pos >= _text.Length)
                    return CssToken.Url(builder.ToString());
                if (Current == ')')
                {
                    _pos++;
                    return CssToken.Url(builder.ToString());
                }
                ConsumeBadUrlRemnants();
                return CssToken.BadUrl;
            }
            if (c is '"' or '\'' or '(' || IsNonPrintable(c))
            {
                _pos++;
                ConsumeBadUrlRemnants();
                return CssToken.BadUrl;
            }
            if (c == '\\')
            {
                if (!IsValidEscape(c, At(1)))
                {
                    _pos++;
                    ConsumeBadUrlRemnants();
                    return CssToken.BadUrl;
                }
                _pos++;
                AppendCodePoint(builder, ConsumeEscapedCodePoint());
                continue;
            }
            builder.Append(c);
            _pos++;
        }
    }

    // §4.3.14.
    private void ConsumeBadUrlRemnants()
    {
        while (_pos < _text.Length)
        {
            char c = _text[_pos];
            if (c == ')')
            {
                _pos++;
                return;
            }
            if (IsValidEscape(c, At(1)))
            {
                _pos++;
                ConsumeEscapedCodePoint();
                continue;
            }
            _pos++;
        }
    }

    // §4.3.11.
    private string ConsumeIdentSequence()
    {
        int run = _pos;
        StringBuilder? builder = null;
        while (true)
        {
            char c = Current;
            if (IsIdentCodePoint(c))
            {
                _pos++;
                continue;
            }
            if (IsValidEscape(c, At(1)) && _pos < _text.Length)
            {
                builder ??= new StringBuilder();
                builder.Append(_text, run, _pos - run);
                _pos++;
                AppendCodePoint(builder, ConsumeEscapedCodePoint());
                run = _pos;
                continue;
            }
            break;
        }
        if (builder is null)
            return _text.Substring(run, _pos - run);
        return builder.Append(_text, run, _pos - run).ToString();
    }

    // §4.3.7, after the backslash.
    private int ConsumeEscapedCodePoint()
    {
        if (_pos >= _text.Length)
            return 0xFFFD;
        char c = _text[_pos];
        if (char.IsAsciiHexDigit(c))
        {
            int value = 0;
            for (int digits = 0; digits < 6 && char.IsAsciiHexDigit(Current); digits++)
            {
                value = value * 16 + HexValue(Current);
                _pos++;
            }
            if (IsWhitespace(Current))
                _pos++;
            return value == 0 || value is >= 0xD800 and <= 0xDFFF || value > 0x10FFFF ? 0xFFFD : value;
        }
        if (char.IsHighSurrogate(c) && char.IsLowSurrogate(At(1)))
        {
            _pos += 2;
            return char.ConvertToUtf32(c, _text[_pos - 1]);
        }
        _pos++;
        return c;
    }

    private static void AppendCodePoint(StringBuilder builder, int codePoint)
    {
        if (codePoint < 0x10000)
            builder.Append((char)codePoint);
        else
            builder.Append(char.ConvertFromUtf32(codePoint));
    }

    private static int HexValue(char c) =>
        c <= '9' ? c - '0'
        : c <= 'F' ? c - 'A' + 10
        : c - 'a' + 10;

    private static bool IsWhitespace(char c) => c is ' ' or '\t' or '\n';

    private static bool IsNonPrintable(char c) =>
        c <= '\u0008' || c == '\u000B' || c is >= '\u000E' and <= '\u001F' || c == '\u007F';

    // Any non-ASCII code point, as Chrome reads it, rather than the narrower ranges of the newest Syntax draft.
    private static bool IsIdentStart(char c) => char.IsAsciiLetter(c) || c == '_' || c >= '\u0080';

    private static bool IsIdentCodePoint(char c) => IsIdentStart(c) || char.IsAsciiDigit(c) || c == '-';

    private static bool IsValidEscape(char first, char second) => first == '\\' && second != '\n';

    private static bool StartsIdentSequence(char first, char second, char third) =>
        first switch
        {
            '-' => IsIdentStart(second) || second == '-' || IsValidEscape(second, third),
            '\\' => IsValidEscape(first, second),
            _ => IsIdentStart(first),
        };

    private static bool StartsNumber(char first, char second, char third) =>
        first switch
        {
            '+' or '-' => char.IsAsciiDigit(second) || (second == '.' && char.IsAsciiDigit(third)),
            '.' => char.IsAsciiDigit(second),
            _ => char.IsAsciiDigit(first),
        };
}
