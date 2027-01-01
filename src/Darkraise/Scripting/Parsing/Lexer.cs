using System.Globalization;
using System.Numerics;
using System.Text;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Parsing;

/// <summary>
/// ECMAScript 2020's lexical grammar, one token at a time. The parser tells it where a <c>/</c> starts a regular
/// expression (<see cref="RescanRegExp"/>) and where a <c>}</c> continues a template (<see cref="RescanTemplate"/>).
/// </summary>
internal sealed class Lexer
{
    private static readonly Dictionary<string, TokenKind> Keywords = new(StringComparer.Ordinal)
    {
        ["break"] = TokenKind.Break,
        ["case"] = TokenKind.Case,
        ["catch"] = TokenKind.Catch,
        ["class"] = TokenKind.Class,
        ["const"] = TokenKind.Const,
        ["continue"] = TokenKind.Continue,
        ["debugger"] = TokenKind.Debugger,
        ["default"] = TokenKind.Default,
        ["delete"] = TokenKind.Delete,
        ["do"] = TokenKind.Do,
        ["else"] = TokenKind.Else,
        ["enum"] = TokenKind.Enum,
        ["export"] = TokenKind.Export,
        ["extends"] = TokenKind.Extends,
        ["false"] = TokenKind.False,
        ["finally"] = TokenKind.Finally,
        ["for"] = TokenKind.For,
        ["function"] = TokenKind.Function,
        ["if"] = TokenKind.If,
        ["import"] = TokenKind.Import,
        ["in"] = TokenKind.In,
        ["instanceof"] = TokenKind.Instanceof,
        ["new"] = TokenKind.New,
        ["null"] = TokenKind.Null,
        ["return"] = TokenKind.Return,
        ["super"] = TokenKind.Super,
        ["switch"] = TokenKind.Switch,
        ["this"] = TokenKind.This,
        ["throw"] = TokenKind.Throw,
        ["true"] = TokenKind.True,
        ["try"] = TokenKind.Try,
        ["typeof"] = TokenKind.Typeof,
        ["var"] = TokenKind.Var,
        ["void"] = TokenKind.Void,
        ["while"] = TokenKind.While,
        ["with"] = TokenKind.With,
    };

    private static readonly Dictionary<string, TokenKind>.AlternateLookup<ReadOnlySpan<char>> KeywordLookup =
        Keywords.GetAlternateLookup<ReadOnlySpan<char>>();

    private readonly string _source;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> _nameLookup;
    private readonly StringBuilder _buffer = new();
    private int _position;
    private int _line = 1;
    private int _lineStart;

    public bool IsModule { get; init; }

    public Lexer(string source, CancellationToken cancellationToken)
    {
        _source = source;
        _cancellationToken = cancellationToken;
        _nameLookup = _names.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    public readonly record struct State(int Position, int Line, int LineStart);

    public State Save() => new(_position, _line, _lineStart);

    public void Restore(State state) => (_position, _line, _lineStart) = state;

    public (int Line, int Column) PositionOf(int offset)
    {
        if (offset >= _lineStart && offset <= _position)
            return (_line, offset - _lineStart + 1);
        // An error before the current line, or after a rescan moved back: count from the start, once per error.
        int line = 1;
        int lineStart = 0;
        for (int i = 0; i < offset && i < _source.Length; i++)
        {
            char c = _source[i];
            if (c == '\r' && i + 1 < _source.Length && _source[i + 1] == '\n')
                continue;
            if (IsLineTerminator(c))
            {
                line++;
                lineStart = i + 1;
            }
        }
        return (line, offset - lineStart + 1);
    }

    // A first line that starts with #! is a comment (ES2023 §12.5).
    public void SkipHashbang()
    {
        if (!_source.StartsWith("#!", StringComparison.Ordinal))
            return;
        while (_position < _source.Length && !IsLineTerminator(_source[_position]))
            _position++;
    }

    public Token Next()
    {
        Read(out Token token);
        return token;
    }

    // Writes it where it is kept: copying one from place to place costs more than reading many of them.
    public void Read(out Token token)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        Heap.Step();
        int before = _position;
        bool newline = SkipTrivia();
        token = default;
        token.Start = _position;
        token.Line = _line;
        token.Column = _position - _lineStart + 1;
        token.NewlineBefore = newline;
        if (_position >= _source.Length)
        {
            token.Kind = TokenKind.EndOfInput;
            token.End = _position;
            Heap.StepText(_position - before);
            return;
        }

        char c = _source[_position];
        if (c is >= '0' and <= '9' || (c == '.' && Peek(1) is >= '0' and <= '9'))
            ReadNumber(ref token);
        else if (c is '"' or '\'')
            ReadString(ref token, c);
        else if (c == '`')
        {
            _position++;
            ReadTemplatePart(ref token);
        }
        else if (IsIdentifierStart(c) || c == '\\' || char.IsHighSurrogate(c))
            ReadIdentifier(ref token);
        else if (c == '#' && (IsIdentifierStart(Peek(1)) || Peek(1) == '\\' || char.IsHighSurrogate(Peek(1))))
        {
            _position++;
            ReadIdentifier(ref token);
            token.Kind = TokenKind.PrivateName;
            token.Value = Intern("#" + token.Value);
        }
        else
            ReadPunctuator(ref token, c);
        token.End = _position;
        Heap.StepText(_position - before);
    }

    /// <summary>Reads a regular expression literal from a <c>/</c> or <c>/=</c> token the parser met where an expression starts.</summary>
    public Token RescanRegExp(Token slash)
    {
        Restore(new State(slash.Start + 1, slash.Line, slash.Start - slash.Column + 1));
        bool inClass = false;
        int start = _position;
        while (true)
        {
            if (_position >= _source.Length || IsLineTerminator(_source[_position]))
                throw Error("Invalid regular expression: missing /", slash.Start);
            char c = _source[_position++];
            if (c == '\\')
            {
                if (_position >= _source.Length || IsLineTerminator(_source[_position]))
                    throw Error("Invalid regular expression: missing /", slash.Start);
                _position++;
            }
            else if (c == '[')
                inClass = true;
            else if (c == ']')
                inClass = false;
            else if (c == '/' && !inClass)
                break;
        }
        Heap.StepText(_position - start);
        Heap.Allocate(Heap.StringBytes(_position - start));
        string pattern = _source[start..(_position - 1)];
        int flagsStart = _position;
        while (_position < _source.Length && (IsIdentifierPart(_source[_position]) || _source[_position] == '\\'))
        {
            if (_source[_position] == '\\')
                throw Error("Invalid regular expression flags", slash.Start);
            _position++;
        }
        string flags = _source[flagsStart.._position];
        if (!Runtime.RegExpProgram.AreFlags(flags))
            throw Error("Invalid regular expression flags", slash.Start);
        return slash with { Kind = TokenKind.RegExp, End = _position, Value = pattern, Flags = flags };
    }

    /// <summary>Reads the template part after a substitution, from the <c>}</c> token that ends the substitution.</summary>
    public Token RescanTemplate(Token rightBrace)
    {
        Restore(new State(rightBrace.Start + 1, rightBrace.Line, rightBrace.Start - rightBrace.Column + 1));
        Token token = rightBrace;
        ReadTemplatePart(ref token);
        token.End = _position;
        Heap.StepText(token.End - token.Start);
        return token;
    }

    public ScriptSyntaxException Error(string message, int offset)
    {
        (int line, int column) = PositionOf(offset);
        return new ScriptSyntaxException(ScriptErrorKind.Syntax, message, line, column);
    }

    private char Peek(int ahead) => _position + ahead < _source.Length ? _source[_position + ahead] : '\0';

    private void NewLine(int afterTerminator)
    {
        _line++;
        _lineStart = afterTerminator;
    }

    // Skips whitespace and comments; returns whether a line terminator was among them.
    private bool SkipTrivia()
    {
        bool newline = _position == 0;
        bool sawNewline = false;
        while (_position < _source.Length)
        {
            char c = _source[_position];
            if (c is '\n' or '\r' or '\u2028' or '\u2029')
            {
                _position++;
                if (c == '\r' && Peek(0) == '\n')
                    _position++;
                NewLine(_position);
                newline = true;
                sawNewline = true;
            }
            else if (
                c is ' ' or '\t' or '\v' or '\f' or '\u00A0' or '\uFEFF'
                || (c > 127 && char.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator)
            )
                _position++;
            else if (c == '/' && Peek(1) == '/')
                SkipLineComment();
            else if (c == '/' && Peek(1) == '*')
            {
                int start = _position;
                _position += 2;
                while (true)
                {
                    if (_position >= _source.Length)
                        throw Error("Invalid or unexpected token", start);
                    char d = _source[_position++];
                    if (d == '*' && Peek(0) == '/')
                    {
                        _position++;
                        break;
                    }
                    if (d is '\n' or '\r' or '\u2028' or '\u2029')
                    {
                        if (d == '\r' && Peek(0) == '\n')
                            _position++;
                        NewLine(_position);
                        newline = true;
                        sawNewline = true;
                    }
                }
            }
            // Annex B's HTML-like comments, which inline scripts still carry, and no module.
            else if (!IsModule && c == '<' && Peek(1) == '!' && Peek(2) == '-' && Peek(3) == '-')
                SkipLineComment();
            else if (!IsModule && c == '-' && Peek(1) == '-' && Peek(2) == '>' && newline)
                SkipLineComment();
            else
                break;
        }
        return sawNewline;
    }

    private void SkipLineComment()
    {
        while (_position < _source.Length && !IsLineTerminator(_source[_position]))
            _position++;
    }

    private void ReadPunctuator(ref Token token, char c)
    {
        char n1 = Peek(1);
        char n2 = Peek(2);
        char n3 = Peek(3);
        (TokenKind kind, int length) = c switch
        {
            '{' => (TokenKind.LeftBrace, 1),
            '}' => (TokenKind.RightBrace, 1),
            '(' => (TokenKind.LeftParen, 1),
            ')' => (TokenKind.RightParen, 1),
            '[' => (TokenKind.LeftBracket, 1),
            ']' => (TokenKind.RightBracket, 1),
            ';' => (TokenKind.Semicolon, 1),
            ',' => (TokenKind.Comma, 1),
            ':' => (TokenKind.Colon, 1),
            '~' => (TokenKind.Tilde, 1),
            '.' => n1 == '.' && n2 == '.' ? (TokenKind.Ellipsis, 3) : (TokenKind.Dot, 1),
            '?' => n1 switch
            {
                '?' => n2 == '=' ? (TokenKind.QuestionQuestionAssign, 3) : (TokenKind.QuestionQuestion, 2),
                // ?. followed by a digit is the conditional operator before a number: a?.5:b.
                '.' when n2 is < '0' or > '9' => (TokenKind.QuestionDot, 2),
                _ => (TokenKind.Question, 1),
            },
            '<' => n1 switch
            {
                '<' => n2 == '=' ? (TokenKind.ShiftLeftAssign, 3) : (TokenKind.ShiftLeft, 2),
                '=' => (TokenKind.LessEqual, 2),
                _ => (TokenKind.Less, 1),
            },
            '>' => n1 switch
            {
                '>' when n2 == '>' => n3 == '=' ? (TokenKind.UnsignedShiftRightAssign, 4) : (TokenKind.UnsignedShiftRight, 3),
                '>' => n2 == '=' ? (TokenKind.ShiftRightAssign, 3) : (TokenKind.ShiftRight, 2),
                '=' => (TokenKind.GreaterEqual, 2),
                _ => (TokenKind.Greater, 1),
            },
            '=' => n1 switch
            {
                '=' => n2 == '=' ? (TokenKind.StrictEqual, 3) : (TokenKind.Equal, 2),
                '>' => (TokenKind.Arrow, 2),
                _ => (TokenKind.Assign, 1),
            },
            '!' => n1 == '=' ? (n2 == '=' ? (TokenKind.StrictNotEqual, 3) : (TokenKind.NotEqual, 2)) : (TokenKind.Bang, 1),
            '+' => n1 switch
            {
                '+' => (TokenKind.PlusPlus, 2),
                '=' => (TokenKind.PlusAssign, 2),
                _ => (TokenKind.Plus, 1),
            },
            '-' => n1 switch
            {
                '-' => (TokenKind.MinusMinus, 2),
                '=' => (TokenKind.MinusAssign, 2),
                _ => (TokenKind.Minus, 1),
            },
            '*' => n1 switch
            {
                '*' => n2 == '=' ? (TokenKind.StarStarAssign, 3) : (TokenKind.StarStar, 2),
                '=' => (TokenKind.StarAssign, 2),
                _ => (TokenKind.Star, 1),
            },
            '/' => n1 == '=' ? (TokenKind.SlashAssign, 2) : (TokenKind.Slash, 1),
            '%' => n1 == '=' ? (TokenKind.PercentAssign, 2) : (TokenKind.Percent, 1),
            '&' => n1 switch
            {
                '&' => n2 == '=' ? (TokenKind.AmpAmpAssign, 3) : (TokenKind.AmpAmp, 2),
                '=' => (TokenKind.AmpAssign, 2),
                _ => (TokenKind.Amp, 1),
            },
            '|' => n1 switch
            {
                '|' => n2 == '=' ? (TokenKind.PipePipeAssign, 3) : (TokenKind.PipePipe, 2),
                '=' => (TokenKind.PipeAssign, 2),
                _ => (TokenKind.Pipe, 1),
            },
            '^' => n1 == '=' ? (TokenKind.CaretAssign, 2) : (TokenKind.Caret, 1),
            _ => throw Error("Invalid or unexpected token", _position),
        };
        token.Kind = kind;
        _position += length;
    }

    private void ReadIdentifier(ref Token token)
    {
        int start = _position;
        bool escaped = false;
        bool first = true;
        _buffer.Clear();
        while (_position < _source.Length)
        {
            char c = _source[_position];
            if (c == '\\')
            {
                if (Peek(1) != 'u')
                    throw Error("Invalid or unexpected token", _position);
                if (!escaped)
                {
                    _buffer.Append(_source, start, _position - start);
                    escaped = true;
                }
                int escapeStart = _position;
                _position += 2;
                int codePoint = ReadUnicodeEscapeBody(escapeStart);
                if (!(first ? IsIdentifierStart(codePoint) : IsIdentifierPart(codePoint)))
                    throw Error("Invalid Unicode escape sequence", escapeStart);
                _buffer.Append(char.ConvertFromUtf32(codePoint));
            }
            else
            {
                bool pair =
                    char.IsHighSurrogate(c) && _position + 1 < _source.Length && char.IsLowSurrogate(_source[_position + 1]);
                int codePoint = pair ? char.ConvertToUtf32(c, _source[_position + 1]) : c;
                if (!(first ? IsIdentifierStart(codePoint) : IsIdentifierPart(codePoint)))
                {
                    if (first)
                        throw Error("Invalid or unexpected token", _position);
                    break;
                }
                int length = pair ? 2 : 1;
                if (escaped)
                    _buffer.Append(_source, _position, length);
                _position += length;
            }
            first = false;
        }

        ReadOnlySpan<char> name = escaped ? _buffer.ToString().AsSpan() : _source.AsSpan(start, _position - start);
        token.Escaped = escaped;
        token.Kind = TokenKind.Identifier;
        if (KeywordLookup.TryGetValue(name, out TokenKind keyword))
        {
            token.Kind = escaped ? TokenKind.EscapedKeyword : keyword;
        }
        token.Value = Intern(name);
    }

    // The escape after "\u": four hex digits or {code point}.
    private int ReadUnicodeEscapeBody(int escapeStart)
    {
        if (Peek(0) == '{')
        {
            _position++;
            int value = 0;
            int digits = 0;
            while (Peek(0) != '}')
            {
                int digit = HexValue(Peek(0));
                if (digit < 0)
                    throw Error("Invalid Unicode escape sequence", escapeStart);
                value = value * 16 + digit;
                if (value > 0x10FFFF)
                    throw Error("Undefined Unicode code-point", escapeStart);
                digits++;
                _position++;
            }
            if (digits == 0)
                throw Error("Invalid Unicode escape sequence", escapeStart);
            _position++;
            return value;
        }
        int result = 0;
        for (int i = 0; i < 4; i++)
        {
            int digit = HexValue(Peek(0));
            if (digit < 0)
                throw Error("Invalid Unicode escape sequence", escapeStart);
            result = result * 16 + digit;
            _position++;
        }
        return result;
    }

    private string Intern(ReadOnlySpan<char> name)
    {
        if (_nameLookup.TryGetValue(name, out string? interned))
            return interned;
        Heap.Allocate(Heap.StringBytes(name.Length));
        string value = name.ToString();
        _names.Add(value, value);
        return value;
    }

    private void ReadNumber(ref Token token)
    {
        int start = _position;
        token.Kind = TokenKind.Number;
        bool hasTail = false;
        char c = _source[_position];
        char next = Peek(1);
        if (c == '0' && next is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
        {
            int radix =
                next is 'x' or 'X' ? 16
                : next is 'o' or 'O' ? 8
                : 2;
            _position += 2;
            int digitsStart = _position;
            bool separated = ReadDigits(radix);
            if (_position == digitsStart)
                throw Error("Invalid or unexpected token", start);
            token.Number = ParseRadix(NumberText(digitsStart, separated), radix);
        }
        else if (c == '0' && next == '_')
            throw Error("Numeric separator can not be used after leading 0.", start + 1);
        else if (c == '0' && next is >= '0' and <= '9')
        {
            // Annex B's legacy octal (017), or a decimal with a leading zero (019, 08.5).
            _position++;
            bool octal = true;
            while (_position < _source.Length && _source[_position] is >= '0' and <= '9')
            {
                if (_source[_position] >= '8')
                    octal = false;
                _position++;
            }
            token.LegacyOctal = true;
            if (octal)
                token.Number = ParseRadix(_source.AsSpan(start + 1, _position - start - 1), 8);
            else
            {
                bool separated = ReadDecimalTail();
                token.Number = double.Parse(NumberText(start, separated), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
        else
        {
            bool separated = ReadDigits(10);
            int tail = _position;
            separated |= ReadDecimalTail();
            hasTail = _position > tail;
            token.Number = double.Parse(NumberText(start, separated), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        if (_position < _source.Length)
        {
            char after = _source[_position];
            if (after == 'n' && !token.LegacyOctal && !hasTail)
            {
                Heap.Allocate(Heap.StringBytes(_position - start));
                token.BigInt = _source.Substring(start, _position - start).Replace("_", "", StringComparison.Ordinal);
                _position++;
                after = Peek(0);
            }
            if (after is >= '0' and <= '9' || IsIdentifierStart(after) || after == '\\' || char.IsHighSurrogate(after))
                throw Error("Invalid or unexpected token", start);
        }
    }

    // Digits, with single underscores between them. Returns whether there were any underscores.
    private bool ReadDigits(int radix)
    {
        int start = _position;
        bool separated = false;
        while (_position < _source.Length)
        {
            char c = _source[_position];
            if (c == '_' && _position > start)
            {
                _position++;
                separated = true;
                if (Peek(0) == '_')
                    throw Error("Only one underscore is allowed as numeric separator", _position);
                if (DigitValue(Peek(0)) is var next && (next < 0 || next >= radix))
                    throw Error("Numeric separators are not allowed at the end of numeric literals", _position);
            }
            else if (DigitValue(c) is var digit && digit >= 0 && digit < radix)
                _position++;
            else
                break;
        }
        return separated;
    }

    private ReadOnlySpan<char> NumberText(int start, bool separated)
    {
        ReadOnlySpan<char> text = _source.AsSpan(start, _position - start);
        return separated ? text.ToString().Replace("_", "", StringComparison.Ordinal) : text;
    }

    // The fraction and exponent after a decimal's integer digits. Returns whether they have underscores.
    private bool ReadDecimalTail()
    {
        bool separated = false;
        if (Peek(0) == '.')
        {
            _position++;
            separated = ReadDigits(10);
        }
        if (Peek(0) is 'e' or 'E')
        {
            int exponent = _position;
            _position++;
            if (Peek(0) is '+' or '-')
                _position++;
            if (Peek(0) is < '0' or > '9')
                throw Error("Invalid or unexpected token", exponent);
            separated |= ReadDigits(10);
        }
        return separated;
    }

    private static double ParseRadix(ReadOnlySpan<char> digits, int radix)
    {
        ulong value = 0;
        int i = 0;
        int bits =
            radix == 16 ? 4
            : radix == 8 ? 3
            : 1;
        for (; i < digits.Length && value < (1UL << 52); i++)
            value = value * (ulong)radix + (ulong)DigitValue(digits[i]);
        if (i == digits.Length)
            return value;

        // Past 2^53: exact in a BigInteger, then rounded to nearest, ties to even.
        var big = new BigInteger(value);
        for (; i < digits.Length; i++)
        {
            big = big * radix + DigitValue(digits[i]);
            if (big.GetBitLength() > 1024)
                return double.PositiveInfinity;
        }
        return RoundToDouble(big);
    }

    internal static double RoundToDouble(BigInteger value)
    {
        long length = (long)value.GetBitLength();
        if (length <= 53)
            return (double)(ulong)value;
        if (length > 1024)
            return double.PositiveInfinity;
        int shift = (int)(length - 54);
        BigInteger top = value >> shift;
        bool sticky = !(value & ((BigInteger.One << shift) - 1)).IsZero;
        ulong mantissa = (ulong)top;
        // mantissa holds 54 bits: 53 kept and the rounding bit.
        bool round = (mantissa & 1) == 1 && (sticky || (mantissa & 2) == 2);
        mantissa >>= 1;
        if (round)
            mantissa++;
        return Math.ScaleB(mantissa, shift + 1);
    }

    private void ReadString(ref Token token, char quote)
    {
        int start = _position;
        _position++;
        _buffer.Clear();
        int runStart = _position;
        while (true)
        {
            if (_position >= _source.Length)
                throw Error("Invalid or unexpected token", start);
            char c = _source[_position];
            if (c == quote)
                break;
            if (c is '\n' or '\r')
                throw Error("Invalid or unexpected token", start);
            if (c == '\\')
            {
                _buffer.Append(_source, runStart, _position - runStart);
                ReadEscape(template: false, ref token);
                runStart = _position;
                continue;
            }
            _position++;
        }
        _buffer.Append(_source, runStart, _position - runStart);
        _position++;
        token.Kind = TokenKind.String;
        token.Value = Taken();
    }

    // From the backtick or the closing brace of a substitution, to the backtick or "${".
    private void ReadTemplatePart(ref Token token)
    {
        int start = _position - 1;
        token.TemplateError = null;
        _buffer.Clear();
        int runStart = _position;
        while (true)
        {
            if (_position >= _source.Length)
                throw Error("Unterminated template literal", start);
            char c = _source[_position];
            if (c == '`')
            {
                _buffer.Append(_source, runStart, _position - runStart);
                _position++;
                token.TemplateTail = true;
                break;
            }
            if (c == '$' && Peek(1) == '{')
            {
                _buffer.Append(_source, runStart, _position - runStart);
                _position += 2;
                token.TemplateTail = false;
                break;
            }
            if (c == '\\')
            {
                _buffer.Append(_source, runStart, _position - runStart);
                ReadTemplateEscape(ref token);
                runStart = _position;
                continue;
            }
            if (c is '\r' or '\n' or '\u2028' or '\u2029')
            {
                _buffer.Append(_source, runStart, _position - runStart);
                _position++;
                if (c == '\r' && Peek(0) == '\n')
                    _position++;
                // A template's CR and CRLF are LF in its value; LS and PS stay.
                _buffer.Append(c is '\r' or '\n' ? '\n' : c);
                NewLine(_position);
                runStart = _position;
                continue;
            }
            _position++;
        }
        token.Kind = TokenKind.Template;
        token.Value = token.TemplateError is null ? Taken() : null;
    }

    private string Taken()
    {
        Heap.Allocate(Heap.StringBytes(_buffer.Length));
        return _buffer.ToString();
    }

    // Keeps the first malformed escape for the parser, which knows whether the template is tagged, and reads on.
    private void ReadTemplateEscape(ref Token token)
    {
        int start = _position;
        bool isLast = start + 1 >= _source.Length;
        if (token.TemplateError is null || isLast || IsLineTerminator(_source[start + 1]))
        {
            try
            {
                ReadEscape(template: true, ref token);
                return;
            }
            catch (ScriptSyntaxException e) when (!isLast)
            {
                token.TemplateError = e;
            }
        }
        _position = start + 2;
    }

    // A template part's own text, its CR and CRLF being LF as in its value.
    public string RawTemplate(in Token part)
    {
        int start = part.Start + 1;
        string text = _source[start..(part.End - (part.TemplateTail ? 1 : 2))];
        return text.Contains('\r') ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n') : text;
    }

    // From the backslash; appends the escape's value to the buffer.
    private void ReadEscape(bool template, ref Token token)
    {
        int start = _position;
        _position++;
        if (_position >= _source.Length)
            throw Error(template ? "Unterminated template literal" : "Invalid or unexpected token", start);
        char c = _source[_position++];
        switch (c)
        {
            case 'n':
                _buffer.Append('\n');
                break;
            case 't':
                _buffer.Append('\t');
                break;
            case 'r':
                _buffer.Append('\r');
                break;
            case 'b':
                _buffer.Append('\b');
                break;
            case 'f':
                _buffer.Append('\f');
                break;
            case 'v':
                _buffer.Append('\v');
                break;
            case '\r':
                if (Peek(0) == '\n')
                    _position++;
                NewLine(_position);
                break;
            case '\n' or '\u2028' or '\u2029':
                NewLine(_position);
                break;
            case 'x':
            {
                int high = HexValue(Peek(0));
                int low = HexValue(Peek(1));
                if (high < 0 || low < 0)
                    throw Error("Invalid hexadecimal escape sequence", start);
                _position += 2;
                _buffer.Append((char)(high * 16 + low));
                break;
            }
            case 'u':
            {
                int codePoint = ReadUnicodeEscapeBody(start);
                if (codePoint > 0xFFFF)
                    _buffer.Append(char.ConvertFromUtf32(codePoint));
                else
                    _buffer.Append((char)codePoint);
                break;
            }
            case '0' when Peek(0) is < '0' or > '9':
                _buffer.Append('\0');
                break;
            case >= '0' and <= '7':
            {
                if (template)
                    throw Error("Octal escape sequences are not allowed in template strings", start);
                int value = c - '0';
                int maxDigits = c <= '3' ? 3 : 2;
                for (int i = 1; i < maxDigits && Peek(0) is >= '0' and <= '7'; i++)
                    value = value * 8 + (_source[_position++] - '0');
                _buffer.Append((char)value);
                token.LegacyOctal = true;
                break;
            }
            case '8' or '9':
                if (template)
                    throw Error("\\8 and \\9 are not allowed in template strings", start);
                _buffer.Append(c);
                token.LegacyOctal = true;
                break;
            default:
                if (char.IsHighSurrogate(c) && Peek(0) is var low2 && char.IsLowSurrogate(low2))
                {
                    _buffer.Append(c).Append(low2);
                    _position++;
                }
                else
                    _buffer.Append(c);
                break;
        }
    }

    private static int HexValue(char c) =>
        c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1,
        };

    private static int DigitValue(char c) => HexValue(c);

    public static bool IsLineTerminator(char c) => c is '\n' or '\r' or '\u2028' or '\u2029';

    public static bool IsIdentifierStart(int c)
    {
        if (c < 128)
            return c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '$' or '_';
        if (c is >= 0xD800 and <= 0xDFFF)
            return false;
        return CharUnicodeInfo.GetUnicodeCategory(c) switch
        {
            UnicodeCategory.UppercaseLetter
            or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter
            or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber => c != VerticalTilde,
            _ => IsOtherIdStart(c),
        };
    }

    public static bool IsIdentifierPart(int c)
    {
        if (c < 128)
            return c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '$' or '_';
        if (c is 0x200C or 0x200D)
            return true;
        if (c is >= 0xD800 and <= 0xDFFF)
            return false;
        return CharUnicodeInfo.GetUnicodeCategory(c) switch
        {
            UnicodeCategory.UppercaseLetter
            or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter
            or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber
            or UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.DecimalDigitNumber
            or UnicodeCategory.ConnectorPunctuation => c != VerticalTilde,
            _ => IsOtherIdStart(c) || c is 0xB7 or 0x387 or >= 0x1369 and <= 0x1371 or 0x19DA or 0x30FB or 0xFF65,
        };
    }

    // A letter by category, but Unicode's Pattern_Syntax, so in no identifier.
    private const int VerticalTilde = 0x2E2F;

    // Unicode's Other_ID_Start; IsIdentifierPart holds Other_ID_Continue.
    private static bool IsOtherIdStart(int c) => c is 0x1885 or 0x1886 or 0x2118 or 0x212E or 0x309B or 0x309C;
}
