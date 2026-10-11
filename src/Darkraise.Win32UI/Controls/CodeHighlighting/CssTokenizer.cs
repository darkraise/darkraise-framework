namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for CSS. Distinguishes selector context from declaration-block context,
/// carrying both across lines via <see cref="TokenizerState"/>, and resumes multi-line
/// <c>/* … */</c> block comments. Selectors highlight tags, classes, ids and pseudo-elements;
/// declarations highlight properties, values, units, hex colours, functions and strings.
/// </summary>
public sealed class CssTokenizer : ISyntaxTokenizer
{
    private const int CtxSelector = 0;
    private const int CtxBlock = 1;
    private const int CtxComment = 2;

    public CodeLanguage Language => CodeLanguage.Css;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxComment)
        {
            int cStart = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > cStart)
                output.Add(new CodeToken(cStart, c.Pos - cStart, TokenKind.Comment));
            if (!closed)
                return;
            state.Context = state.Data;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int loopStart = c.Pos;

            if (c.Current == '/' && c.Peek() == '*')
            {
                int start = c.Pos;
                bool closed = c.ScanUntil("*/");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                if (!closed)
                {
                    state.Data = state.Context;
                    state.Context = CtxComment;
                    return;
                }
                continue;
            }

            if (state.Context == CtxSelector)
                ScanSelectorToken(ref c, ref state, output);
            else
                ScanBlockToken(ref c, ref state, output);

            if (c.Pos == loopStart)
            {
                EmitFallback(ref c, output);
            }
        }
    }

    private static void ScanSelectorToken(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output)
    {
        char ch = c.Current;
        int start = c.Pos;

        if (ch == '{')
        {
            c.Advance();
            output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
            state.Context = CtxBlock;
            return;
        }

        if (ch == '}')
        {
            c.Advance();
            output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
            return;
        }

        if (ch == '@')
        {
            c.Advance();
            ScanCssName(ref c);
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Keyword));
            return;
        }

        if (ch == '.')
        {
            c.Advance();
            ScanCssName(ref c);
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Attribute));
            return;
        }

        if (ch == '#')
        {
            c.Advance();
            ScanCssName(ref c);
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
            return;
        }

        if (ch == ':')
        {
            c.Advance();
            if (c.Current == ':')
                c.Advance();
            ScanCssName(ref c);
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Keyword));
            return;
        }

        if (ch == '*')
        {
            c.Advance();
            output.Add(new CodeToken(start, 1, TokenKind.Tag));
            return;
        }

        if (ch == '"' || ch == '\'')
        {
            ScanCssString(ref c, output, start, ch);
            return;
        }

        if (LexerCursor.IsIdentifierStart(ch) || ch == '-')
        {
            ScanCssName(ref c);
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Tag));
            return;
        }

        EmitFallback(ref c, output);
    }

    private static void ScanBlockToken(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output)
    {
        char ch = c.Current;
        int start = c.Pos;

        if (ch == '}')
        {
            c.Advance();
            output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
            state.Context = CtxSelector;
            return;
        }

        if (ch == '{')
        {
            c.Advance();
            output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
            return;
        }

        if (ch == ';')
        {
            c.Advance();
            output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
            return;
        }

        if (ch == '"' || ch == '\'')
        {
            ScanCssString(ref c, output, start, ch);
            return;
        }

        if (ch == '#' && IsHexDigit(c.Peek()))
        {
            c.Advance();
            while (!c.Eof && IsHexDigit(c.Current))
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
            return;
        }

        if (ch == '!')
        {
            c.Advance();
            ScanCssName(ref c);
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Keyword));
            return;
        }

        if (
            LexerCursor.IsDigit(ch)
            || (ch == '.' && LexerCursor.IsDigit(c.Peek()))
            || ((ch == '-' || ch == '+') && (LexerCursor.IsDigit(c.Peek()) || c.Peek() == '.'))
        )
        {
            if (ch == '-' || ch == '+')
                c.Advance();
            c.ScanNumber();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
            return;
        }

        if (LexerCursor.IsIdentifierStart(ch) || ch == '-')
        {
            ScanCssName(ref c);
            char next = PeekNonSpace(ref c);

            if (next == ':')
            {
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Property));
                return;
            }

            if (next == '(')
            {
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Function));
                return;
            }

            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Constant));
            return;
        }

        EmitFallback(ref c, output);
    }

    private static void ScanCssString(ref LexerCursor c, List<CodeToken> output, int start, char quote)
    {
        c.ScanString(quote);
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
    }

    private static void ScanCssName(ref LexerCursor c)
    {
        if (c.Current == '-' && c.Peek() == '-')
            c.Advance(2);
        while (!c.Eof && (LexerCursor.IsIdentifierPart(c.Current) || c.Current == '-'))
            c.Advance();
    }

    private static char PeekNonSpace(ref LexerCursor c)
    {
        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        return i < c.Length ? c.Line[i] : '\0';
    }

    private static void EmitFallback(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        char ch = c.Current;
        TokenKind kind = ch switch
        {
            '(' or ')' or '[' or ']' or '{' or '}' or ',' or ';' or ':' or '.' => TokenKind.Punctuation,
            '>' or '+' or '~' or '*' or '/' or '=' or '|' or '^' or '$' or '&' or '!' => TokenKind.Operator,
            _ => TokenKind.Default,
        };
        c.Advance();
        output.Add(new CodeToken(start, c.Pos - start, kind));
    }

    private static bool IsHexDigit(char ch) => Uri.IsHexDigit(ch);
}
