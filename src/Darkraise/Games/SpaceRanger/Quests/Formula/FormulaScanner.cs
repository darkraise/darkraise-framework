using static Darkraise.Games.SpaceRanger.Quests.Formula.FormulaTokenKind;

namespace Darkraise.Games.SpaceRanger.Quests.Formula;

/// <summary>Port of upstream <c>formula/scanner.ts</c>.</summary>
internal sealed class FormulaScanner(string text)
{
    private const string IdentifierChars = "qwertyuiopasdfghjklzxcvbnmQWERTYUIOPASDFGHJKLZXCVBNM01234567890_";

    private int _pos;

    public FormulaToken Scan()
    {
        if (_pos >= text.Length)
            return new FormulaToken(End, _pos, _pos, "");
        char c = text[_pos];
        if (IsWhitespace(c))
            return ScanWhitespace();

        char? next = LookAhead();
        if (c == '.' && next == '.')
            return Take(DotDot, 2);
        if (c == '<' && next == '>')
            return Take(NotEqual, 2);
        if (c == '>' && next == '=')
            return Take(GreaterOrEqual, 2);
        if (c == '<' && next == '=')
            return Take(LessOrEqual, 2);
        if (c == '>')
            return Take(Greater, 1);
        if (c == '<')
            return Take(Less, 1);
        if (char.IsAsciiDigit(c))
            return ScanNumber();

        FormulaTokenKind? single = c switch
        {
            '(' => OpenBrace,
            ')' => CloseBrace,
            '[' => OpenParen,
            ']' => CloseParen,
            '/' => Slash,
            '*' => Asterisk,
            '+' => Plus,
            '-' => Minus,
            '=' => Equal,
            ';' => Semicolon,
            _ => null,
        };
        if (single is { } kind)
            return Take(kind, 1);
        return ScanIdentifierOrKeyword();
    }

    private static bool IsWhitespace(char c) => c is ' ' or '\n' or '\r' or '\t';

    private char? LookAhead() => _pos + 1 < text.Length ? text[_pos + 1] : null;

    private FormulaToken Take(FormulaTokenKind kind, int length)
    {
        var token = new FormulaToken(kind, _pos, _pos + length, text.Substring(_pos, length));
        _pos += length;
        return token;
    }

    private FormulaToken ScanWhitespace()
    {
        int start = _pos;
        while (_pos < text.Length && IsWhitespace(text[_pos]))
            _pos++;
        return new FormulaToken(WhiteSpace, start, _pos, text[start.._pos]);
    }

    private FormulaToken ScanIdentifierOrKeyword()
    {
        int start = _pos;
        FormulaTokenKind? keyword = null;
        while (_pos < text.Length && IdentifierChars.Contains(text[_pos]))
        {
            _pos++;
            keyword = KeywordKind(text[start.._pos]);
            // Some quests write "[p1] mod1000" with no space.
            if (keyword is not null)
                break;
        }
        if (start == _pos)
            throw new FormulaSyntaxException(_pos, $"Unknown character '{text[_pos]}' at {_pos}.");
        return new FormulaToken(keyword ?? Identifier, start, _pos, text[start.._pos]);
    }

    private static FormulaTokenKind? KeywordKind(string word) =>
        word switch
        {
            "mod" => Mod,
            "div" => Div,
            "to" => To,
            "in" => In,
            "and" => And,
            "or" => Or,
            _ => null,
        };

    private FormulaToken ScanNumber()
    {
        bool dotSeen = false;
        int start = _pos;
        int? trailingSpacesStart = null;
        while (_pos < text.Length)
        {
            bool isSpace = false;
            char c = text[_pos];
            if (char.IsAsciiDigit(c)) { }
            else if (c is '.' or ',')
            {
                if (dotSeen)
                    break;
                char? after = LookAhead();
                if (after is '.' or ',')
                    break;
                dotSeen = true;
            }
            else if (c == ' ')
                isSpace = true;
            else
                break;

            // Spaces inside a number belong to it ("10 000"); trailing spaces are left for the next token.
            if (isSpace)
                trailingSpacesStart ??= _pos;
            else
                trailingSpacesStart = null;
            _pos++;
        }
        if (trailingSpacesStart is { } trailing)
            _pos = trailing;
        return new FormulaToken(Number, start, _pos, text[start.._pos]);
    }
}
