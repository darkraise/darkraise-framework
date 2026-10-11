namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Line-oriented YAML tokenizer: highlights comments, document markers, list items, mapping
/// keys, and a small set of scalar value kinds (quoted strings, numbers, constants, anchors /
/// aliases, tags, and block-scalar indicators). Block-scalar bodies are not parsed precisely.
/// </summary>
public sealed class YamlTokenizer : ISyntaxTokenizer
{
    private static readonly HashSet<string> _constants = new(StringComparer.OrdinalIgnoreCase)
    {
        "true",
        "false",
        "yes",
        "no",
        "on",
        "off",
        "null",
    };

    public CodeLanguage Language => CodeLanguage.Yaml;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);
        c.SkipWhitespace();

        if (c.Eof)
            return;

        if (TryDocumentMarker(ref c, output))
            return;

        bool valueMode = false;

        while (!c.Eof)
        {
            int loopStart = c.Pos;
            c.SkipWhitespace();
            if (c.Eof)
                break;

            char ch = c.Current;

            if (ch == '#' && (c.Pos == 0 || char.IsWhiteSpace(line[c.Pos - 1])))
            {
                int cs = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(cs, c.Pos - cs, TokenKind.Comment));
                break;
            }

            if (!valueMode)
            {
                if (ch == '-' && (c.Peek() == ' ' || c.Peek() == '\0'))
                {
                    int ds = c.Pos;
                    c.Advance();
                    output.Add(new CodeToken(ds, c.Pos - ds, TokenKind.Punctuation));
                    continue;
                }

                if (TryMappingKey(ref c, output))
                {
                    valueMode = true;
                    continue;
                }
            }

            ScanValueToken(ref c, output);

            if (c.Pos == loopStart)
                c.Advance();
        }

        state = default;
    }

    private static bool TryDocumentMarker(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        if (c.StartsWith("---") || c.StartsWith("..."))
        {
            int after = start + 3;
            bool rest = true;
            for (int i = after; i < c.Length; i++)
            {
                if (c.Line[i] != ' ' && c.Line[i] != '\t')
                {
                    rest = false;
                    break;
                }
            }
            if (rest)
            {
                c.Advance(3);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Preprocessor));
                return true;
            }
        }
        return false;
    }

    private static bool TryMappingKey(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        char first = c.Current;
        if (!(char.IsLetterOrDigit(first) || first == '_' || first == '-' || first == '.'))
            return false;

        int p = c.Pos;
        while (p < c.Length)
        {
            char k = c.Line[p];
            if (char.IsLetterOrDigit(k) || k == '_' || k == '-' || k == '.')
                p++;
            else
                break;
        }

        if (p < c.Length && c.Line[p] == ':')
        {
            bool boundary = p + 1 >= c.Length || c.Line[p + 1] == ' ' || c.Line[p + 1] == '\t';
            if (boundary)
            {
                c.Advance(p - start);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Property));

                int cs = c.Pos;
                c.Advance();
                output.Add(new CodeToken(cs, c.Pos - cs, TokenKind.Punctuation));
                return true;
            }
        }

        return false;
    }

    private static void ScanValueToken(ref LexerCursor c, List<CodeToken> output)
    {
        char ch = c.Current;
        int start = c.Pos;

        if (ch == '"')
        {
            c.ScanString('"');
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            return;
        }

        if (ch == '\'')
        {
            c.ScanString('\'', '\0');
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            return;
        }

        if (ch == '#')
        {
            // A '#' only begins a comment when preceded by whitespace (or at line start); otherwise
            // it belongs to the surrounding bare scalar (e.g. a URL fragment or a colour like #fff).
            if (c.Pos == 0 || char.IsWhiteSpace(c.Line[c.Pos - 1]))
            {
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
            }
            else
            {
                ScanBareScalar(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
            }
            return;
        }

        if (
            (ch == '|' || ch == '>')
            && (c.Peek() == ' ' || c.Peek() == '\0' || c.Peek() == '-' || c.Peek() == '+' || LexerCursor.IsDigit(c.Peek()))
        )
        {
            c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Operator));
            return;
        }

        if (ch == '&' || ch == '*')
        {
            c.Advance();
            while (!c.Eof && LexerCursor.IsIdentifierPart(c.Current))
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
            return;
        }

        if (ch == '!')
        {
            c.Advance();
            if (c.Current == '!')
                c.Advance();
            while (
                !c.Eof
                && (
                    LexerCursor.IsIdentifierPart(c.Current)
                    || c.Current == '/'
                    || c.Current == ':'
                    || c.Current == '.'
                    || c.Current == '-'
                )
            )
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Type));
            return;
        }

        if (
            LexerCursor.IsDigit(ch)
            || (ch == '-' && LexerCursor.IsDigit(c.Peek()))
            || (ch == '.' && LexerCursor.IsDigit(c.Peek()))
        )
        {
            if (ch == '-')
                c.Advance();
            c.ScanNumber();
            if (!c.Eof && c.Current != ' ' && c.Current != '\t' && c.Current != ',')
            {
                ScanBareScalar(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
            }
            else
            {
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
            }
            return;
        }

        if (ch == '~')
        {
            c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Constant));
            return;
        }

        if (LexerCursor.IsIdentifierStart(ch))
        {
            ScanBareScalar(ref c);
            string text = c.Line.Substring(start, c.Pos - start);
            var kind = _constants.Contains(text) ? TokenKind.Constant : TokenKind.Default;
            output.Add(new CodeToken(start, c.Pos - start, kind));
            return;
        }

        if (ch is '{' or '}' or '[' or ']' or ',' or ':')
        {
            c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Punctuation));
            return;
        }

        c.Advance();
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
    }

    private static void ScanBareScalar(ref LexerCursor c)
    {
        while (!c.Eof)
        {
            char k = c.Current;
            // '#' is intentionally NOT a terminator here: inside a bare scalar it is a literal
            // character (a comment '#' is always preceded by whitespace, which already breaks the loop).
            if (k == ' ' || k == '\t' || k == ',' || k == '{' || k == '}' || k == '[' || k == ']')
                break;
            c.Advance();
        }
    }
}
