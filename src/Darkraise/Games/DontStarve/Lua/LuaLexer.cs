namespace Darkraise.Games.DontStarve.Lua;

using System.Text;

/// <summary>
/// Lua 5.1 lexer, as Don't Starve Together's scripts need it: long brackets of any level, every numeric form the 5.1
/// reader accepts, short strings with their escapes. There is no goto in 5.1, so "goto" is a name. Comments go to a
/// side list, not the token stream, so a definition's doc block can be read from above it.
/// </summary>
internal static class LuaLexer
{
    private static readonly Dictionary<string, LuaTokenKind> Keywords = new(StringComparer.Ordinal)
    {
        ["and"] = LuaTokenKind.And,
        ["break"] = LuaTokenKind.Break,
        ["do"] = LuaTokenKind.Do,
        ["else"] = LuaTokenKind.Else,
        ["elseif"] = LuaTokenKind.Elseif,
        ["end"] = LuaTokenKind.End,
        ["false"] = LuaTokenKind.False,
        ["for"] = LuaTokenKind.For,
        ["function"] = LuaTokenKind.Function,
        ["if"] = LuaTokenKind.If,
        ["in"] = LuaTokenKind.In,
        ["local"] = LuaTokenKind.Local,
        ["nil"] = LuaTokenKind.Nil,
        ["not"] = LuaTokenKind.Not,
        ["or"] = LuaTokenKind.Or,
        ["repeat"] = LuaTokenKind.Repeat,
        ["return"] = LuaTokenKind.Return,
        ["then"] = LuaTokenKind.Then,
        ["true"] = LuaTokenKind.True,
        ["until"] = LuaTokenKind.Until,
        ["while"] = LuaTokenKind.While,
    };

    /// <summary>Lexes <paramref name="text"/>; positions start at (lineOffset, columnOffset), and the column offset
    /// applies to the first line only, so a slice of a document lexes with the document's own positions.</summary>
    public static LuaLexResult Lex(string text, int lineOffset = 0, int columnOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cursor = new Cursor(text, lineOffset, columnOffset);
        cursor.Run();
        return new LuaLexResult(cursor.Tokens, cursor.Comments, cursor.OpenLongBracketLevel)
        {
            UnfinishedLongBracket = cursor.UnfinishedLongBracket,
        };
    }

    /// <summary>The level of the long comment or long string <paramref name="text"/> ends inside, or -1: what
    /// <see cref="Lex"/> reports as <see cref="LuaLexResult.OpenLongBracketLevel"/>, without building any token, which
    /// makes it about four times faster on a megabyte script.</summary>
    public static int OpenLongBracketLevel(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cursor = new Cursor(text, 0, 0);
        cursor.Skip();
        return cursor.OpenLongBracketLevel;
    }

    internal static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c == '_';

    internal static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private sealed class Cursor(string text, int lineOffset, int columnOffset)
    {
        private int _pos;
        private int _line = lineOffset;
        private int _column = columnOffset;
        private int _lastTokenLine = int.MinValue;

        public List<LuaToken> Tokens { get; } = [];

        public List<LuaComment> Comments { get; } = [];

        public int OpenLongBracketLevel { get; private set; } = -1;

        public (int Line, int Column, bool IsComment)? UnfinishedLongBracket { get; private set; }

        private bool AtEnd => _pos >= text.Length;

        private char Peek(int ahead = 0) => _pos + ahead < text.Length ? text[_pos + ahead] : '\0';

        private void Advance()
        {
            if (text[_pos] == '\n')
            {
                _line++;
                _column = 0;
            }
            else
            {
                _column++;
            }
            _pos++;
        }

        public void Run()
        {
            if (Peek() == '﻿')
                _pos++;
            // Lua 5.1's loader skips a first line that starts with '#'.
            if (Peek() == '#')
            {
                while (!AtEnd && Peek() != '\n')
                    Advance();
            }
            while (true)
            {
                SkipWhitespace();
                if (AtEnd)
                    break;
                int line = _line;
                int column = _column;
                char c = Peek();
                if (c == '-' && Peek(1) == '-')
                {
                    ReadComment();
                    continue;
                }
                LuaTokenKind kind;
                string value;
                if (IsNameStart(c))
                {
                    int start = _pos;
                    while (!AtEnd && IsNameChar(Peek()))
                        Advance();
                    value = text[start.._pos];
                    kind = Keywords.TryGetValue(value, out var keyword) ? keyword : LuaTokenKind.Name;
                }
                else if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(Peek(1))))
                {
                    value = ReadNumber();
                    kind = LuaTokenKind.NumberLiteral;
                }
                else if (c is '"' or '\'')
                {
                    (kind, value) = ReadShortString(c);
                }
                else if (c == '[' && LongBracketLevel() is >= 0 and var level)
                {
                    value = ReadLongBracket(level, out bool closed);
                    kind = closed ? LuaTokenKind.StringLiteral : LuaTokenKind.Error;
                    if (!closed)
                        UnfinishedLongBracket = (line, column, false);
                }
                else
                {
                    (kind, value) = ReadSymbol();
                }
                Tokens.Add(new LuaToken(kind, value, line, column, _line, _column, _lastTokenLine != line));
                _lastTokenLine = _line;
            }
            Tokens.Add(new LuaToken(LuaTokenKind.Eof, "", _line, _column, _line, _column, _lastTokenLine != _line));
        }

        // Run's walk without tokens: only comments, strings, long brackets, names and numbers move it differently from
        // one character at a time (a name or a number can swallow a '-' or a '[' that would otherwise open one).
        public void Skip()
        {
            if (Peek() == '﻿')
                _pos++;
            if (Peek() == '#')
                SkipLine();
            while (!AtEnd)
            {
                char c = Peek();
                if (c == '-' && Peek(1) == '-')
                {
                    _pos += 2;
                    if (Peek() == '[' && LongBracketLevel() is >= 0 and var commentLevel)
                    {
                        if (!SkipLongBracket(commentLevel))
                            return;
                    }
                    else
                    {
                        SkipLine();
                    }
                }
                else if (IsNameStart(c))
                {
                    while (!AtEnd && IsNameChar(Peek()))
                        _pos++;
                }
                else if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(Peek(1))))
                {
                    SkipNumber();
                }
                else if (c is '"' or '\'')
                {
                    SkipShortString(c);
                }
                else if (c == '[' && LongBracketLevel() is >= 0 and var level)
                {
                    if (!SkipLongBracket(level))
                        return;
                }
                else
                {
                    _pos++;
                }
            }
        }

        private void SkipLine()
        {
            int end = text.IndexOf('\n', _pos);
            _pos = end < 0 ? text.Length : end;
        }

        private bool SkipLongBracket(int level)
        {
            string closer = "]" + new string('=', level) + "]";
            int at = text.IndexOf(closer, _pos + level + 2, StringComparison.Ordinal);
            if (at < 0)
            {
                _pos = text.Length;
                OpenLongBracketLevel = level;
                return false;
            }
            _pos = at + closer.Length;
            return true;
        }

        private void SkipNumber()
        {
            while (!AtEnd && (char.IsAsciiDigit(Peek()) || Peek() == '.'))
                _pos++;
            if (Peek() is 'e' or 'E')
            {
                _pos++;
                if (Peek() is '+' or '-')
                    _pos++;
            }
            while (!AtEnd && (char.IsAsciiLetterOrDigit(Peek()) || Peek() == '_'))
                _pos++;
        }

        private void SkipShortString(char quote)
        {
            _pos++;
            while (!AtEnd)
            {
                char c = Peek();
                if (c == quote)
                {
                    _pos++;
                    return;
                }
                if (c == '\n')
                    return;
                _pos +=
                    c == '\\' && Peek(1) == '\r' && Peek(2) == '\n' ? 3
                    : c == '\\' ? 2
                    : 1;
            }
        }

        private void SkipWhitespace()
        {
            while (!AtEnd && Peek() is ' ' or '\t' or '\r' or '\n' or '\f' or '\v')
                Advance();
        }

        private void ReadComment()
        {
            int line = _line;
            int column = _column;
            bool standalone = _lastTokenLine != line;
            Advance();
            Advance();
            if (Peek() == '[' && LongBracketLevel() is >= 0 and var level)
            {
                string body = ReadLongBracket(level, out bool closed);
                if (!closed)
                    UnfinishedLongBracket = (line, column, true);
                Comments.Add(new LuaComment(line, _line, body, standalone));
                return;
            }
            int start = _pos;
            while (!AtEnd && Peek() != '\n')
                Advance();
            Comments.Add(new LuaComment(line, line, text[start.._pos].TrimEnd('\r'), standalone));
        }

        // At a '[': the level of the long bracket that opens here, or -1 when it is a plain '['.
        private int LongBracketLevel()
        {
            int i = _pos + 1;
            int level = 0;
            while (i < text.Length && text[i] == '=')
            {
                level++;
                i++;
            }
            return i < text.Length && text[i] == '[' ? level : -1;
        }

        private string ReadLongBracket(int level, out bool closed)
        {
            for (int i = 0; i < level + 2; i++)
                Advance();
            if (Peek() == '\r')
                Advance();
            if (Peek() == '\n')
                Advance();
            var body = new StringBuilder();
            while (!AtEnd)
            {
                if (Peek() == ']' && ClosesLongBracket(level))
                {
                    for (int i = 0; i < level + 2; i++)
                        Advance();
                    closed = true;
                    return body.ToString();
                }
                body.Append(Peek());
                Advance();
            }
            closed = false;
            OpenLongBracketLevel = level;
            return body.ToString();
        }

        private bool ClosesLongBracket(int level)
        {
            int i = _pos + 1;
            for (int k = 0; k < level; k++, i++)
            {
                if (i >= text.Length || text[i] != '=')
                    return false;
            }
            return i < text.Length && text[i] == ']';
        }

        // Lua 5.1's read_numeral: digits and dots, an optional exponent sign, then any letters, digits or underscores.
        private string ReadNumber()
        {
            int start = _pos;
            while (!AtEnd && (char.IsAsciiDigit(Peek()) || Peek() == '.'))
                Advance();
            if (Peek() is 'e' or 'E')
            {
                Advance();
                if (Peek() is '+' or '-')
                    Advance();
            }
            while (!AtEnd && (char.IsAsciiLetterOrDigit(Peek()) || Peek() == '_'))
                Advance();
            return text[start.._pos];
        }

        private (LuaTokenKind Kind, string Value) ReadShortString(char quote)
        {
            Advance();
            var value = new StringBuilder();
            while (!AtEnd)
            {
                char c = Peek();
                if (c == quote)
                {
                    Advance();
                    return (LuaTokenKind.StringLiteral, value.ToString());
                }
                if (c == '\n')
                    break;
                if (c == '\\')
                {
                    Advance();
                    if (AtEnd)
                        break;
                    ReadEscape(value);
                    continue;
                }
                value.Append(c);
                Advance();
            }
            return (LuaTokenKind.Error, value.ToString());
        }

        private void ReadEscape(StringBuilder value)
        {
            char e = Peek();
            switch (e)
            {
                case 'n':
                    value.Append('\n');
                    Advance();
                    return;
                case 't':
                    value.Append('\t');
                    Advance();
                    return;
                case 'r':
                    value.Append('\r');
                    Advance();
                    return;
                case 'a':
                    value.Append('\a');
                    Advance();
                    return;
                case 'b':
                    value.Append('\b');
                    Advance();
                    return;
                case 'f':
                    value.Append('\f');
                    Advance();
                    return;
                case 'v':
                    value.Append('\v');
                    Advance();
                    return;
                case '\n':
                    value.Append('\n');
                    Advance();
                    return;
                case '\r':
                    Advance();
                    if (Peek() == '\n')
                        Advance();
                    value.Append('\n');
                    return;
            }
            if (char.IsAsciiDigit(e))
            {
                int code = 0;
                for (int i = 0; i < 3 && char.IsAsciiDigit(Peek()); i++)
                {
                    code = (code * 10) + (Peek() - '0');
                    Advance();
                }
                value.Append((char)Math.Min(code, 255));
                return;
            }
            // Lua 5.1 keeps any other escaped character as itself.
            value.Append(e);
            Advance();
        }

        private (LuaTokenKind Kind, string Value) ReadSymbol()
        {
            char c = Peek();
            char next = Peek(1);
            (LuaTokenKind kind, int length) = c switch
            {
                '+' => (LuaTokenKind.Plus, 1),
                '-' => (LuaTokenKind.Minus, 1),
                '*' => (LuaTokenKind.Star, 1),
                '/' => (LuaTokenKind.Slash, 1),
                '%' => (LuaTokenKind.Percent, 1),
                '^' => (LuaTokenKind.Caret, 1),
                '#' => (LuaTokenKind.Hash, 1),
                '=' => next == '=' ? (LuaTokenKind.Equal, 2) : (LuaTokenKind.Assign, 1),
                '~' => next == '=' ? (LuaTokenKind.NotEqual, 2) : (LuaTokenKind.Error, 1),
                '<' => next == '=' ? (LuaTokenKind.LessEqual, 2) : (LuaTokenKind.Less, 1),
                '>' => next == '=' ? (LuaTokenKind.GreaterEqual, 2) : (LuaTokenKind.Greater, 1),
                '(' => (LuaTokenKind.LeftParen, 1),
                ')' => (LuaTokenKind.RightParen, 1),
                '{' => (LuaTokenKind.LeftBrace, 1),
                '}' => (LuaTokenKind.RightBrace, 1),
                '[' => (LuaTokenKind.LeftBracket, 1),
                ']' => (LuaTokenKind.RightBracket, 1),
                ';' => (LuaTokenKind.Semicolon, 1),
                ':' => (LuaTokenKind.Colon, 1),
                ',' => (LuaTokenKind.Comma, 1),
                '.' => next == '.'
                    ? (Peek(2) == '.' ? (LuaTokenKind.Ellipsis, 3) : (LuaTokenKind.Concat, 2))
                    : (LuaTokenKind.Dot, 1),
                _ => (LuaTokenKind.Error, 1),
            };
            int start = _pos;
            for (int i = 0; i < length; i++)
                Advance();
            return (kind, text[start.._pos]);
        }
    }
}
