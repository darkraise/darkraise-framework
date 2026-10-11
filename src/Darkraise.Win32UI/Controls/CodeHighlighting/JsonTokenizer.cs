namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Tokenizer for JSON, tolerant of JSONC extensions (line and block comments). Double-quoted
/// strings are classified as <see cref="TokenKind.Property"/> when followed by a colon and
/// <see cref="TokenKind.StringLiteral"/> otherwise; <c>true</c>/<c>false</c>/<c>null</c> map to
/// <see cref="TokenKind.Constant"/>. Block comments carry across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class JsonTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;

    private static readonly HashSet<string> _constants = new() { "true", "false", "null" };

    public CodeLanguage Language => CodeLanguage.Json;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment)
        {
            int commentStart = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > commentStart) // skip an empty continuation line — never emit a zero-length token
                output.Add(new CodeToken(commentStart, c.Pos - commentStart, TokenKind.Comment));
            if (!closed)
            {
                state.Context = CtxBlockComment;
                return;
            }
            state.Context = CtxNone;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int start = c.Pos;
            char ch = c.Current;

            if (ch == '/' && c.Peek() == '/')
            {
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                continue;
            }

            if (ch == '/' && c.Peek() == '*')
            {
                c.Advance(2);
                bool closed = c.ScanUntil("*/");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                if (!closed)
                {
                    state.Context = CtxBlockComment;
                    return;
                }
                continue;
            }

            if (ch == '"')
            {
                c.ScanString('"');
                TokenKind kind = IsPropertyKey(line, c.Pos) ? TokenKind.Property : TokenKind.StringLiteral;
                output.Add(new CodeToken(start, c.Pos - start, kind));
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '-' && LexerCursor.IsDigit(c.Peek())))
            {
                if (ch == '-')
                    c.Advance();
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                string ident = c.ScanIdentifier();
                TokenKind kind = _constants.Contains(ident) ? TokenKind.Constant : TokenKind.Default;
                output.Add(new CodeToken(start, c.Pos - start, kind));
                continue;
            }

            if (ch is '{' or '}' or '[' or ']' or ',' or ':')
            {
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Punctuation));
                continue;
            }

            c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));

            if (c.Pos == start)
                c.Advance();
        }
    }

    private static bool IsPropertyKey(string line, int from)
    {
        int i = from;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
            i++;
        return i < line.Length && line[i] == ':';
    }
}
