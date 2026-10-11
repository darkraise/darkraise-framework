namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Tokenizer for XML and HTML markup. Highlights tags, attributes, quoted attribute values,
/// entities, comments, CDATA sections, processing instructions, and DOCTYPE declarations.
/// Comments (<c>&lt;!-- --&gt;</c>), CDATA (<c>&lt;![CDATA[ ]]&gt;</c>), and tags whose closing
/// <c>&gt;</c> spans multiple lines are carried across lines through <see cref="TokenizerState"/>.
/// </summary>
public sealed class XmlTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxComment = 1;
    private const int CtxCdata = 2;
    private const int CtxInsideTag = 3;
    private const int CtxPi = 4;
    private const int CtxDoctype = 5;

    private readonly CodeLanguage _language;

    public XmlTokenizer(CodeLanguage language = CodeLanguage.Xml) => _language = language;

    public CodeLanguage Language => _language;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        switch (state.Context)
        {
            case CtxComment:
                if (!ResumeUntil(ref c, "-->", TokenKind.Comment, output))
                    return;
                state.Context = CtxNone;
                break;
            case CtxCdata:
                if (!ResumeUntil(ref c, "]]>", TokenKind.StringLiteral, output))
                    return;
                state.Context = CtxNone;
                break;
            case CtxInsideTag:
                if (!ScanTagInterior(ref c, output))
                {
                    state.Context = CtxInsideTag;
                    return;
                }
                state.Context = CtxNone;
                break;
            case CtxPi:
                if (!ResumeUntil(ref c, "?>", TokenKind.Preprocessor, output))
                    return;
                state.Context = CtxNone;
                break;
            case CtxDoctype:
                if (!ResumeUntil(ref c, ">", TokenKind.Preprocessor, output))
                    return;
                state.Context = CtxNone;
                break;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int pos = c.Pos;

            if (c.Current == '<')
            {
                if (c.StartsWith("<!--"))
                {
                    int start = c.Pos;
                    bool closed = c.ScanUntil("-->");
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                    if (!closed)
                    {
                        state.Context = CtxComment;
                        return;
                    }
                }
                else if (c.StartsWith("<![CDATA["))
                {
                    int start = c.Pos;
                    bool closed = c.ScanUntil("]]>");
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                    if (!closed)
                    {
                        state.Context = CtxCdata;
                        return;
                    }
                }
                else if (c.StartsWith("<?"))
                {
                    int start = c.Pos;
                    bool closed = c.ScanUntil("?>");
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Preprocessor));
                    if (!closed)
                    {
                        state.Context = CtxPi;
                        return;
                    }
                }
                else if (c.StartsWith("<!"))
                {
                    int start = c.Pos;
                    bool closed = c.ScanUntil(">");
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Preprocessor));
                    if (!closed)
                    {
                        state.Context = CtxDoctype;
                        return;
                    }
                }
                else
                {
                    if (c.StartsWith("</"))
                    {
                        output.Add(new CodeToken(c.Pos, 2, TokenKind.Punctuation));
                        c.Advance(2);
                    }
                    else
                    {
                        output.Add(new CodeToken(c.Pos, 1, TokenKind.Punctuation));
                        c.Advance();
                    }

                    ScanTagName(ref c, output);

                    if (!ScanTagInterior(ref c, output))
                    {
                        state.Context = CtxInsideTag;
                        return;
                    }
                }
            }
            else if (c.Current == '&')
            {
                ScanEntity(ref c, output);
            }
            else
            {
                int start = c.Pos;
                while (!c.Eof && c.Current != '<' && c.Current != '&')
                    c.Advance();
                if (c.Pos > start)
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
            }

            if (c.Pos == pos && !c.Eof)
            {
                output.Add(new CodeToken(c.Pos, 1, TokenKind.Default));
                c.Advance();
            }
        }
    }

    private static bool ResumeUntil(ref LexerCursor c, string terminator, TokenKind kind, List<CodeToken> output)
    {
        int start = c.Pos;
        bool closed = c.ScanUntil(terminator);
        if (c.Pos > start)
            output.Add(new CodeToken(start, c.Pos - start, kind));
        return closed;
    }

    private static void ScanTagName(ref LexerCursor c, List<CodeToken> output)
    {
        if (c.Eof || !IsTagNameChar(c.Current))
            return;
        int start = c.Pos;
        while (!c.Eof && IsTagNameChar(c.Current))
            c.Advance();
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.Tag));
    }

    private static bool ScanTagInterior(ref LexerCursor c, List<CodeToken> output)
    {
        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                return false;

            int pos = c.Pos;

            if (c.StartsWith("/>"))
            {
                output.Add(new CodeToken(c.Pos, 2, TokenKind.Punctuation));
                c.Advance(2);
                return true;
            }
            if (c.Current == '>')
            {
                output.Add(new CodeToken(c.Pos, 1, TokenKind.Punctuation));
                c.Advance();
                return true;
            }
            if (c.Current == '=')
            {
                output.Add(new CodeToken(c.Pos, 1, TokenKind.Operator));
                c.Advance();
                continue;
            }
            if (c.Current == '"' || c.Current == '\'')
            {
                int start = c.Pos;
                c.ScanString(c.Current, '\0');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }
            if (IsAttributeNameChar(c.Current))
            {
                int start = c.Pos;
                while (!c.Eof && IsAttributeNameChar(c.Current))
                    c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Attribute));
                continue;
            }

            output.Add(new CodeToken(c.Pos, 1, TokenKind.Default));
            c.Advance();

            if (c.Pos == pos)
                c.Advance();
        }
        return false;
    }

    private static void ScanEntity(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        c.Advance();
        int scan = 0;
        while (!c.Eof && c.Current != ';' && c.Current != '<' && c.Current != '&' && scan < 32)
        {
            c.Advance();
            scan++;
        }
        if (!c.Eof && c.Current == ';')
        {
            c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringEscape));
        }
        else
        {
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
        }
    }

    private static bool IsTagNameChar(char ch) => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == ':' || ch == '.';

    private static bool IsAttributeNameChar(char ch) =>
        char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == ':' || ch == '.';
}
