namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Line-oriented Dockerfile tokenizer: highlights hash comments, the leading instruction word of
/// each logical line (<c>FROM</c>, <c>RUN</c>, <c>COPY</c>, …, matched case-insensitively), the
/// <c>AS</c> stage alias inside a <c>FROM</c> line, dollar / brace-wrapped variable expansions,
/// single- and double-quoted strings, and numbers. Everything else falls back to
/// <see cref="TokenKind.Default"/>. No multi-line carry is required (line continuations end with a
/// trailing backslash but each physical line is tokenized independently).
/// </summary>
public sealed class DockerfileTokenizer : ISyntaxTokenizer
{
    private static readonly HashSet<string> _instructions = new(StringComparer.OrdinalIgnoreCase)
    {
        "FROM",
        "RUN",
        "CMD",
        "LABEL",
        "EXPOSE",
        "ENV",
        "ADD",
        "COPY",
        "ENTRYPOINT",
        "VOLUME",
        "USER",
        "WORKDIR",
        "ARG",
        "ONBUILD",
        "STOPSIGNAL",
        "HEALTHCHECK",
        "SHELL",
        "MAINTAINER",
    };

    public CodeLanguage Language => CodeLanguage.Dockerfile;

    private static readonly string[] _completionWords = [.. _instructions];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);
        c.SkipWhitespace();

        if (c.Eof)
        {
            state = default;
            return;
        }

        // A '#' at the first non-blank column is a comment (or a parser directive, but those are
        // still '# key=value' lines — colour the whole thing as a comment).
        if (c.Current == '#')
        {
            int cs = c.Pos;
            c.ScanToEnd();
            output.Add(new CodeToken(cs, c.Pos - cs, TokenKind.Comment));
            state = default;
            return;
        }

        // The leading word of the line is the instruction; remember when it is FROM so a later AS
        // stage alias on the same line can be coloured as a keyword too.
        bool fromLine = false;
        if (LexerCursor.IsIdentifierStart(c.Current))
        {
            int start = c.Pos;
            string word = c.ScanIdentifier();
            if (_instructions.Contains(word))
            {
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Keyword));
                fromLine = string.Equals(word, "FROM", StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
            }
        }

        while (!c.Eof)
        {
            int loopStart = c.Pos;
            c.SkipWhitespace();
            if (c.Eof)
                break;

            char ch = c.Current;

            // Inline comments only begin when '#' is preceded by whitespace; a bare '#' inside a
            // value (e.g. a colour or a fragment) stays Default.
            if (ch == '#' && c.Pos > 0 && char.IsWhiteSpace(line[c.Pos - 1]))
            {
                int cs = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(cs, c.Pos - cs, TokenKind.Comment));
                break;
            }

            if (ch == '$')
            {
                int start = c.Pos;
                char next = c.Peek();

                if (next == '{')
                {
                    c.Advance(2);
                    while (!c.Eof && c.Current != '}')
                        c.Advance();
                    if (!c.Eof)
                        c.Advance();
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Variable));
                    continue;
                }

                if (LexerCursor.IsIdentifierStart(next) && next != '$')
                {
                    c.Advance();
                    while (!c.Eof && LexerCursor.IsIdentifierPart(c.Current) && c.Current != '$')
                        c.Advance();
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Variable));
                    continue;
                }
            }

            if (ch == '"')
            {
                int start = c.Pos;
                c.ScanString('"');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (ch == '\'')
            {
                int start = c.Pos;
                c.ScanString('\'', '\0');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (LexerCursor.IsDigit(ch))
            {
                int start = c.Pos;
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                int start = c.Pos;
                string word = c.ScanIdentifier();
                bool isAs = fromLine && string.Equals(word, "AS", StringComparison.OrdinalIgnoreCase);
                output.Add(new CodeToken(start, c.Pos - start, isAs ? TokenKind.Keyword : TokenKind.Default));
                continue;
            }

            if (ch is '[' or ']' or '{' or '}' or '(' or ')' or ',')
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Punctuation));
                continue;
            }

            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
            }

            if (c.Pos == loopStart)
                c.Advance();
        }

        state = default;
    }
}
