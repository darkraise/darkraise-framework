namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Bash / POSIX shell scripts. Recognises shebangs, comments,
/// single- and double-quoted strings, variable expansions (<c>$name</c>, <c>${...}</c>,
/// positional/special parameters), numbers, shell keywords, common builtins, and
/// redirection / logical operators.
/// </summary>
public sealed class BashTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxSingleString = 1;
    private const int CtxDoubleString = 2;

    private static readonly HashSet<string> _keywords = new()
    {
        "if",
        "then",
        "else",
        "elif",
        "fi",
        "for",
        "while",
        "until",
        "do",
        "done",
        "case",
        "esac",
        "in",
        "function",
        "select",
        "time",
        "return",
        "break",
        "continue",
        "local",
        "export",
        "readonly",
        "declare",
        "typeset",
        "unset",
        "source",
        "alias",
        "eval",
        "exec",
        "trap",
        "set",
        "shift",
    };

    private static readonly HashSet<string> _builtins = new()
    {
        "echo",
        "printf",
        "read",
        "cd",
        "pwd",
        "ls",
        "cp",
        "mv",
        "rm",
        "mkdir",
        "touch",
        "cat",
        "grep",
        "sed",
        "awk",
        "cut",
        "sort",
        "uniq",
        "find",
        "test",
        "exit",
        "kill",
        "sudo",
        "chmod",
        "chown",
    };

    public CodeLanguage Language => CodeLanguage.Bash;

    private static readonly string[] _completionWords = [.. _keywords, .. _builtins];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        // Resume a quoted string carried over from a previous line before anything else.
        if (state.Context == CtxSingleString || state.Context == CtxDoubleString)
        {
            int s = c.Pos;
            char quote = state.Context == CtxSingleString ? '\'' : '"';
            char escape = state.Context == CtxSingleString ? '\0' : '\\';
            bool resumed = ResumeQuoted(ref c, quote, escape);
            if (c.Pos > s)
                output.Add(new CodeToken(s, c.Pos - s, TokenKind.StringLiteral));
            if (!resumed)
                return; // still unterminated — keep the carry
            state.Context = CtxNone;
        }
        else if (c.StartsWith("#!"))
        {
            output.Add(new CodeToken(0, line.Length, TokenKind.Preprocessor));
            state = default;
            return;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int loopStart = c.Pos;
            char ch = c.Current;

            if (ch == '#')
            {
                int start = c.Pos;
                bool atLineStart = start == 0 || line[start - 1] == ' ' || line[start - 1] == '\t';
                if (atLineStart)
                {
                    c.ScanToEnd();
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                    continue;
                }
            }

            if (ch == '\'')
            {
                int start = c.Pos;
                c.Advance();
                bool closed = ResumeQuoted(ref c, '\'', '\0');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxSingleString;
                    return;
                }
                continue;
            }

            if (ch == '"')
            {
                int start = c.Pos;
                c.Advance();
                bool closed = ResumeQuoted(ref c, '"', '\\');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxDoubleString;
                    return;
                }
                continue;
            }

            if (ch == '$')
            {
                int start = c.Pos;
                char next = c.Peek();

                if (next == '(')
                {
                    c.Advance(2);
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Operator));
                    continue;
                }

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

                if (LexerCursor.IsDigit(next) || next is '@' or '#' or '?' or '*')
                {
                    c.Advance(2);
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Variable));
                    continue;
                }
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
                string ident = c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, Classify(ident)));
                continue;
            }

            if (ch is '|' or '&' or ';' or '<' or '>' or '=')
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Operator));
                continue;
            }

            if (ch is '(' or ')' or '{' or '}' or '[' or ']')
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

    private static TokenKind Classify(string text)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_builtins.Contains(text))
            return TokenKind.Function;
        return TokenKind.Default;
    }

    /// <summary>
    /// Scan a quoted-string body — the cursor sits just past the opening quote (or at the start of a
    /// continuation line) — up to and including the closing <paramref name="quote"/>. Returns true if
    /// it closed on this line, false if it ran to end of line (the caller carries the string forward).
    /// </summary>
    private static bool ResumeQuoted(ref LexerCursor c, char quote, char escape)
    {
        while (!c.Eof)
        {
            char ch = c.Current;
            if (escape != '\0' && ch == escape)
            {
                c.Advance(2);
                continue;
            }
            c.Advance();
            if (ch == quote)
                return true;
        }
        return false;
    }
}
