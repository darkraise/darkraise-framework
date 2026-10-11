namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Space Rangers HD script source (the code blocks embedded inside a
/// compiled <c>.scr</c> file). C-like: line and nesting block comments, single- and double-quoted
/// strings with backslash escapes, decimal/float/hex-<c>H</c>/binary-<c>B</c> numeric literals,
/// keywords, built-in types, call sites, and operators/punctuation. Block comments nest and carry
/// their depth across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class SrScriptTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;

    private static readonly HashSet<string> _keywords = new()
    {
        "if",
        "else",
        "while",
        "for",
        "break",
        "continue",
        "exit",
        "function",
        "class",
        "try",
        "catch",
        "finally",
        "throw",
    };

    private static readonly HashSet<string> _types = new() { "unknown", "int", "dword", "float", "str", "ref", "array" };

    public CodeLanguage Language => CodeLanguage.SrScript;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment)
        {
            int start = c.Pos;
            int depth = state.Data;
            bool closed = ResumeBlockComment(ref c, ref depth);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
            if (!closed)
            {
                state.Data = depth;
                return;
            }
            state = default;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int pos = c.Pos;
            char ch = c.Current;

            if (ch == '/' && c.Peek() == '/')
            {
                c.ScanToEnd();
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Comment));
                break;
            }

            if (ch == '/' && c.Peek() == '*')
            {
                c.Advance(2);
                int depth = 1;
                bool closed = ResumeBlockComment(ref c, ref depth);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Comment));
                if (!closed)
                {
                    state.Context = CtxBlockComment;
                    state.Data = depth;
                    return;
                }
                continue;
            }

            if (ch is '\'' or '"')
            {
                c.ScanString(ch);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.StringLiteral));
                continue;
            }

            if (LexerCursor.IsDigit(ch))
            {
                ScanNumber(ref c);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Number));
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(pos, c.Pos - pos, Classify(text, in c)));
                continue;
            }

            if (IsTwoCharOperator(ch, c.Peek()))
            {
                c.Advance(2);
                output.Add(new CodeToken(pos, 2, TokenKind.Operator));
                continue;
            }

            c.Advance();
            output.Add(new CodeToken(pos, 1, IsPunctuation(ch) ? TokenKind.Punctuation : TokenKind.Operator));
        }
    }

    /// <summary>
    /// Resume a (possibly nested) block comment. The cursor sits inside the comment;
    /// <paramref name="depth"/> carries the current nesting level. Returns true once the
    /// outermost comment closes on this line, false if it continues past end of line.
    /// </summary>
    private static bool ResumeBlockComment(ref LexerCursor c, ref int depth)
    {
        while (!c.Eof)
        {
            if (c.Current == '/' && c.Peek() == '*')
            {
                depth++;
                c.Advance(2);
                continue;
            }
            if (c.Current == '*' && c.Peek() == '/')
            {
                depth--;
                c.Advance(2);
                if (depth <= 0)
                    return true;
                continue;
            }
            c.Advance();
        }
        return false;
    }

    /// <summary>
    /// Scan a numeric literal at the cursor: decimal, float with an optional <c>e±N</c> exponent,
    /// hex with a trailing <c>h</c>/<c>H</c>, or binary with a trailing <c>b</c>/<c>B</c>. The
    /// exponent sign is only consumed as part of <c>e+</c>/<c>e-</c>, never as a bare operator.
    /// </summary>
    private static void ScanNumber(ref LexerCursor c)
    {
        while (!c.Eof && (char.IsLetterOrDigit(c.Current) || c.Current == '.'))
        {
            if ((c.Current is 'e' or 'E') && (c.Peek() is '+' or '-'))
            {
                c.Advance(2);
                continue;
            }
            c.Advance();
        }
    }

    private static TokenKind Classify(string text, in LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_types.Contains(text))
            return TokenKind.Type;
        // A builtin reads as a builtin even without the parentheses: script sources pass them by name
        // (ImportedFunction('Dist')) as often as they call them.
        if (SyntaxTokenizers.IsKnownName(CodeLanguage.SrScript, text))
            return TokenKind.Builtin;
        if (NextNonSpaceIsCall(in c))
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

    // Two-character operators first, so e.g. "->" is never split into "-" and ">".
    private static bool IsTwoCharOperator(char a, char b) =>
        (a, b) switch
        {
            ('-', '>') or ('=', '=') or ('!', '=') or ('<', '=') or ('>', '=') => true,
            ('<', '<') or ('>', '>') or ('&', '&') or ('|', '|') => true,
            _ => false,
        };

    private static bool IsPunctuation(char ch) => ch is '(' or ')' or '{' or '}' or '[' or ']' or ',' or ';' or ':';
}
