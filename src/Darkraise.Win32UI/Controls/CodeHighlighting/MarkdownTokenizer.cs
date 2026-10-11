namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Line-oriented Markdown tokenizer: highlights ATX headings, emphasis runs (bold / italic),
/// inline code, blockquotes, list markers, and link text / URLs. Fenced code blocks
/// (<c>```</c> / <c>~~~</c>) and HTML comments (<c>&lt;!-- --&gt;</c>) span multiple lines and are
/// carried across lines through <see cref="TokenizerState"/> (the fence delimiter character is
/// stored in <see cref="TokenizerState.Data"/>). Being markup, it offers no completion words.
/// </summary>
public sealed class MarkdownTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxFencedCode = 1;
    private const int CtxHtmlComment = 2;

    private const int MinFenceLength = 3;

    public CodeLanguage Language => CodeLanguage.Markdown;

    public IReadOnlyCollection<string> CompletionWords => [];

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        switch (state.Context)
        {
            case CtxFencedCode:
                if (IsClosingFence(line, (char)state.Data))
                {
                    if (line.Length > 0)
                        output.Add(new CodeToken(0, line.Length, TokenKind.StringLiteral));
                    state = default;
                }
                else if (line.Length > 0)
                {
                    output.Add(new CodeToken(0, line.Length, TokenKind.StringLiteral));
                }
                return;

            case CtxHtmlComment:
                if (!ResumeUntil(ref c, "-->", TokenKind.Comment, output))
                    return;
                state.Context = CtxNone;
                // The comment closed mid-line; block-level prefixes only open from the line start,
                // so scan the remainder inline from the cursor rather than re-checking them.
                ScanInline(ref c, ref state, output);
                return;
        }

        int indentEnd = SkipIndent(line);

        if (TryFenceOpen(line, indentEnd, ref state, output))
            return;

        if (TryHeading(line, indentEnd, output))
            return;

        if (TryBlockquote(line, indentEnd, output))
            return;

        c.Advance(indentEnd);
        TryListMarker(ref c, output);

        ScanInline(ref c, ref state, output);
    }

    private static int SkipIndent(string line)
    {
        int i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
            i++;
        return i;
    }

    private static bool IsClosingFence(string line, char fence)
    {
        int i = SkipIndent(line);
        int run = 0;
        while (i < line.Length && line[i] == fence)
        {
            i++;
            run++;
        }
        if (run < MinFenceLength)
            return false;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
            i++;
        return i >= line.Length;
    }

    private static bool TryFenceOpen(string line, int indentEnd, ref TokenizerState state, List<CodeToken> output)
    {
        if (indentEnd >= line.Length)
            return false;

        char fence = line[indentEnd];
        if (fence != '`' && fence != '~')
            return false;

        int i = indentEnd;
        int run = 0;
        while (i < line.Length && line[i] == fence)
        {
            i++;
            run++;
        }
        if (run < MinFenceLength)
            return false;

        output.Add(new CodeToken(indentEnd, line.Length - indentEnd, TokenKind.StringLiteral));
        state.Context = CtxFencedCode;
        state.Data = fence;
        return true;
    }

    private static bool TryHeading(string line, int indentEnd, List<CodeToken> output)
    {
        int i = indentEnd;
        int hashes = 0;
        while (i < line.Length && line[i] == '#')
        {
            i++;
            hashes++;
        }
        if (hashes == 0 || hashes > 6)
            return false;
        if (i < line.Length && line[i] != ' ' && line[i] != '\t')
            return false;

        output.Add(new CodeToken(indentEnd, line.Length - indentEnd, TokenKind.Keyword));
        return true;
    }

    private static bool TryBlockquote(string line, int indentEnd, List<CodeToken> output)
    {
        if (indentEnd >= line.Length || line[indentEnd] != '>')
            return false;

        output.Add(new CodeToken(indentEnd, line.Length - indentEnd, TokenKind.Comment));
        return true;
    }

    private static void TryListMarker(ref LexerCursor c, List<CodeToken> output)
    {
        char ch = c.Current;

        if ((ch == '-' || ch == '*' || ch == '+') && (c.Peek() == ' ' || c.Peek() == '\t'))
        {
            output.Add(new CodeToken(c.Pos, 1, TokenKind.Punctuation));
            c.Advance();
            return;
        }

        if (LexerCursor.IsDigit(ch))
        {
            int start = c.Pos;
            int i = c.Pos;
            while (i < c.Length && LexerCursor.IsDigit(c.Line[i]))
                i++;
            if (i < c.Length && (c.Line[i] == '.' || c.Line[i] == ')') && (i + 1 >= c.Length || c.Line[i + 1] == ' '))
            {
                c.Advance(i - start + 1);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Punctuation));
            }
        }
    }

    private static void ScanInline(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output)
    {
        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int pos = c.Pos;
            char ch = c.Current;

            if (ch == '<' && c.StartsWith("<!--"))
            {
                int start = c.Pos;
                bool closed = c.ScanUntil("-->");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                if (!closed)
                {
                    state.Context = CtxHtmlComment;
                    return;
                }
                continue;
            }

            if (ch == '`')
            {
                ScanInlineCode(ref c, output);
                continue;
            }

            if (ch == '*' || ch == '_')
            {
                if (TryEmphasis(ref c, output))
                    continue;
            }

            if (ch == '[')
            {
                if (TryLink(ref c, output))
                    continue;
            }

            int textStart = c.Pos;
            while (!c.Eof && !char.IsWhiteSpace(c.Current) && !IsInlineMarker(c.Current))
                c.Advance();
            if (c.Pos > textStart)
            {
                output.Add(new CodeToken(textStart, c.Pos - textStart, TokenKind.Default));
                continue;
            }

            if (c.Pos == pos)
            {
                output.Add(new CodeToken(c.Pos, 1, TokenKind.Default));
                c.Advance();
            }
        }
    }

    private static void ScanInlineCode(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        int ticks = 0;
        while (!c.Eof && c.Current == '`')
        {
            c.Advance();
            ticks++;
        }

        string fence = new string('`', ticks);
        bool closed = c.ScanUntil(fence);
        if (!closed)
            c.ScanToEnd();
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
    }

    private static bool TryEmphasis(ref LexerCursor c, List<CodeToken> output)
    {
        char marker = c.Current;
        int start = c.Pos;
        int open = 0;
        while (!c.Eof && c.Current == marker && open < 3)
        {
            c.Advance();
            open++;
        }

        string terminator = new string(marker, open);
        int bodyStart = c.Pos;
        if (bodyStart >= c.Length || c.Current == ' ' || c.Current == '\t')
        {
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Type));
            return true;
        }

        if (c.ScanUntil(terminator))
        {
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Type));
            return true;
        }

        c.Pos = start + open;
        output.Add(new CodeToken(start, open, TokenKind.Type));
        return true;
    }

    private static bool TryLink(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        int i = c.Pos + 1;
        while (i < c.Length && c.Line[i] != ']' && c.Line[i] != '[')
            i++;
        if (i >= c.Length || c.Line[i] != ']')
            return false;

        int textEnd = i + 1; // past ']'
        output.Add(new CodeToken(start, textEnd - start, TokenKind.Property));
        c.Pos = textEnd;

        if (c.Current == '(')
        {
            int urlStart = c.Pos;
            int depth = 0;
            while (!c.Eof)
            {
                char k = c.Current;
                c.Advance();
                if (k == '(')
                    depth++;
                else if (k == ')')
                {
                    depth--;
                    if (depth == 0)
                        break;
                }
            }
            output.Add(new CodeToken(urlStart, c.Pos - urlStart, TokenKind.StringLiteral));
        }

        return true;
    }

    private static bool ResumeUntil(ref LexerCursor c, string terminator, TokenKind kind, List<CodeToken> output)
    {
        int start = c.Pos;
        bool closed = c.ScanUntil(terminator);
        if (c.Pos > start)
            output.Add(new CodeToken(start, c.Pos - start, kind));
        return closed;
    }

    private static bool IsInlineMarker(char ch) => ch is '`' or '*' or '_' or '[' or '<';
}
