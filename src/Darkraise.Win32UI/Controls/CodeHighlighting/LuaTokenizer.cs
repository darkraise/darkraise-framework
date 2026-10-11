namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Lua source. Handles <c>--</c> line comments, long comments and long
/// strings (<c>[[ ]]</c> / <c>[==[ ]==]</c>) carried across lines via <see cref="TokenizerState"/>
/// with the bracket level stored in <see cref="TokenizerState.Data"/>, single- and double-quoted
/// short strings with backslash escapes, decimal/hex/float/exponent numbers, keywords, control
/// keywords, the <c>nil/true/false</c> constants, built-in libraries, calls, and operators/punctuation.
/// </summary>
public sealed class LuaTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxLongComment = 1;
    private const int CtxLongString = 2;

    public CodeLanguage Language => CodeLanguage.Lua;

    private static readonly HashSet<string> _keywords = new()
    {
        "function",
        "local",
        "end",
        "then",
        "do",
        "return",
        "break",
        "goto",
        "and",
        "or",
        "not",
        "in",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "elseif",
        "else",
        "for",
        "while",
        "repeat",
        "until",
    };

    private static readonly HashSet<string> _constants = new() { "nil", "true", "false" };

    private static readonly HashSet<string> _builtins = new()
    {
        "print",
        "type",
        "pairs",
        "ipairs",
        "tonumber",
        "tostring",
        "require",
        "pcall",
        "setmetatable",
        "table",
        "string",
        "math",
        "io",
        "os",
    };

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _builtins, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context is CtxLongComment or CtxLongString)
        {
            int level = state.Data;
            var kind = state.Context == CtxLongComment ? TokenKind.Comment : TokenKind.StringLiteral;
            int start = c.Pos;
            bool closed = c.ScanUntil(CloseBracket(level));
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, kind));
            if (!closed)
                return;
            state = default;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int pos = c.Pos;
            char current = c.Current;

            if (current == '-' && c.Peek() == '-')
            {
                ScanComment(ref c, ref state, output);
                if (state.Context == CtxLongComment)
                    return;
                continue;
            }

            if (current == '[' && (c.Peek() == '[' || c.Peek() == '='))
            {
                int level = LongBracketLevel(in c);
                if (level >= 0)
                {
                    ScanLongString(ref c, ref state, level, output);
                    if (state.Context == CtxLongString)
                        return;
                    continue;
                }
            }

            if (current is '"' or '\'')
            {
                int start = c.Pos;
                c.ScanString(current);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (LexerCursor.IsIdentifierStart(current))
            {
                int start = c.Pos;
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, ClassifyIdentifier(text, in c)));
                continue;
            }

            if (LexerCursor.IsDigit(current) || (current == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                int start = c.Pos;
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                continue;
            }

            EmitFallback(ref c, output);

            if (c.Pos == pos)
                c.Advance();
        }
    }

    private static void ScanComment(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output)
    {
        int start = c.Pos;
        c.Advance(2); // '--'
        if (c.Current == '[')
        {
            int level = LongBracketLevel(in c);
            if (level >= 0)
            {
                ConsumeLongBracketOpen(ref c, level);
                bool closed = c.ScanUntil(CloseBracket(level));
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                if (!closed)
                {
                    state.Context = CtxLongComment;
                    state.Data = level;
                }
                return;
            }
        }

        c.ScanToEnd();
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
    }

    private static void ScanLongString(ref LexerCursor c, ref TokenizerState state, int level, List<CodeToken> output)
    {
        int start = c.Pos;
        ConsumeLongBracketOpen(ref c, level);
        bool closed = c.ScanUntil(CloseBracket(level));
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        if (!closed)
        {
            state.Context = CtxLongString;
            state.Data = level;
        }
    }

    /// <summary>
    /// If the cursor sits on a Lua long-bracket open (<c>[</c> then zero or more <c>=</c> then <c>[</c>),
    /// return its level (the count of <c>=</c> signs); otherwise return -1. Does not advance.
    /// </summary>
    private static int LongBracketLevel(in LexerCursor c)
    {
        if (c.Current != '[')
            return -1;
        int i = 1;
        while (c.Peek(i) == '=')
            i++;
        return c.Peek(i) == '[' ? i - 1 : -1;
    }

    private static void ConsumeLongBracketOpen(ref LexerCursor c, int level) => c.Advance(level + 2);

    private static string CloseBracket(int level) => "]" + new string('=', level) + "]";

    private static TokenKind ClassifyIdentifier(string text, in LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
        if (_constants.Contains(text))
            return TokenKind.Constant;

        bool isCall = NextNonSpaceIsCall(in c);
        if (_builtins.Contains(text))
            return isCall ? TokenKind.Function : TokenKind.Type;
        if (isCall)
            return TokenKind.Function;
        return TokenKind.Default;
    }

    private static bool NextNonSpaceIsCall(in LexerCursor c)
    {
        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        return i < c.Length && c.Line[i] == '(';
    }

    private static void EmitFallback(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        char ch = c.Current;

        if (ch == '.' && c.Peek() == '.')
        {
            c.Advance(c.Peek(2) == '.' ? 3 : 2); // '..' concat or '...' vararg
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Operator));
            return;
        }

        TokenKind kind =
            ch is '(' or ')' or '[' or ']' or '{' or '}' or ',' or ';' or ':' or '.' ? TokenKind.Punctuation
            : IsOperatorChar(ch) ? TokenKind.Operator
            : TokenKind.Default;
        c.Advance();
        output.Add(new CodeToken(start, c.Pos - start, kind));
    }

    private static bool IsOperatorChar(char c) =>
        c is '+' or '-' or '*' or '/' or '%' or '^' or '#' or '=' or '<' or '>' or '~' or '&' or '|';
}
