namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Line-oriented TOML tokenizer: highlights <c>#</c> comments, table headers (<c>[table]</c> and
/// array-of-tables <c>[[table]]</c>) as tags, bare/quoted keys before <c>=</c> as properties, and a
/// small set of value kinds (basic / literal strings, numbers, and the <c>true</c>/<c>false</c>
/// constants). Multi-line basic (<c>"""</c>) and literal (<c>'''</c>) strings carry across lines via
/// <see cref="TokenizerState"/>. Every non-whitespace character is covered by exactly one token.
/// </summary>
public sealed class TomlTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxMultilineString = 1;

    private static readonly HashSet<string> _constants = new(StringComparer.Ordinal) { "true", "false" };

    private static readonly string[] _completionWords = [.. _constants];

    public CodeLanguage Language => CodeLanguage.Toml;

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxMultilineString)
        {
            char delim = (char)state.Data;
            string terminator = new string(delim, 3);
            int start = c.Pos;
            bool closed = c.ScanUntil(terminator);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }

        c.SkipWhitespace();
        if (c.Eof)
            return;

        // A table header occupies the whole significant line: [name] or [[name]].
        if (c.Current == '[')
        {
            TableHeader(ref c, output);
        }

        bool valueMode = false;

        while (!c.Eof)
        {
            int loopStart = c.Pos;
            c.SkipWhitespace();
            if (c.Eof)
                break;

            char ch = c.Current;

            if (ch == '#')
            {
                int cs = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(cs, c.Pos - cs, TokenKind.Comment));
                break;
            }

            if (ch == '=')
            {
                int es = c.Pos;
                c.Advance();
                output.Add(new CodeToken(es, c.Pos - es, TokenKind.Operator));
                valueMode = true;
                continue;
            }

            if (ch is '"' or '\'')
            {
                ScanString(ref c, ref state, output, valueMode);
                if (state.Context == CtxMultilineString)
                    return;
                continue;
            }

            if (!valueMode && TryKey(ref c, output))
                continue;

            if (LexerCursor.IsDigit(ch) || ((ch == '-' || ch == '+') && LexerCursor.IsDigit(c.Peek())))
            {
                ScanNumberValue(ref c, output);
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                int ws = c.Pos;
                string word = c.ScanIdentifier();
                var kind = _constants.Contains(word) ? TokenKind.Constant : TokenKind.Default;
                output.Add(new CodeToken(ws, c.Pos - ws, kind));
                continue;
            }

            if (ch is '{' or '}' or '[' or ']' or ',' or '.')
            {
                int ps = c.Pos;
                c.Advance();
                output.Add(new CodeToken(ps, 1, TokenKind.Punctuation));
                continue;
            }

            // Fallback so every non-whitespace character is covered.
            output.Add(new CodeToken(c.Pos, 1, TokenKind.Default));
            c.Advance();

            if (c.Pos == loopStart)
                c.Advance();
        }
    }

    /// <summary>
    /// Emit a table header at the cursor: the bracket(s) as punctuation and the dotted name as a tag.
    /// Handles both <c>[table]</c> and array-of-tables <c>[[table]]</c>.
    /// </summary>
    private static void TableHeader(ref LexerCursor c, List<CodeToken> output)
    {
        int open = c.Pos;
        c.Advance();
        if (c.Current == '[')
            c.Advance();
        output.Add(new CodeToken(open, c.Pos - open, TokenKind.Punctuation));

        int nameStart = c.Pos;
        while (!c.Eof && c.Current != ']' && c.Current != '#')
            c.Advance();
        if (c.Pos > nameStart)
            output.Add(new CodeToken(nameStart, c.Pos - nameStart, TokenKind.Tag));

        if (c.Current == ']')
        {
            int close = c.Pos;
            c.Advance();
            if (c.Current == ']')
                c.Advance();
            output.Add(new CodeToken(close, c.Pos - close, TokenKind.Punctuation));
        }
    }

    /// <summary>
    /// Try to consume a bare key (letters, digits, <c>_</c>, <c>-</c>) at the cursor. A key is only
    /// classified as such when the next significant character is <c>=</c> or a <c>.</c> (dotted key).
    /// </summary>
    private static bool TryKey(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        int p = c.Pos;
        while (p < c.Length && IsBareKeyChar(c.Line[p]))
            p++;
        if (p == start)
            return false;

        int q = p;
        while (q < c.Length && (c.Line[q] == ' ' || c.Line[q] == '\t'))
            q++;
        if (q >= c.Length || (c.Line[q] != '=' && c.Line[q] != '.'))
            return false;

        c.Advance(p - start);
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.Property));
        return true;
    }

    private static bool IsBareKeyChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-';

    /// <summary>
    /// Scan a string at the cursor. A leading <c>"""</c> or <c>'''</c> opens a multi-line string that
    /// may carry to the next line via <see cref="TokenizerState"/>; otherwise a single-line basic
    /// (double-quote, backslash escapes) or literal (single-quote, no escapes) string is scanned. A key
    /// position (<paramref name="valueMode"/> false) colours the quoted key as a property.
    /// </summary>
    private static void ScanString(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output, bool valueMode)
    {
        int start = c.Pos;
        char quote = c.Current;

        if (c.Peek(1) == quote && c.Peek(2) == quote)
        {
            string terminator = new string(quote, 3);
            c.Advance(3);
            if (c.ScanUntil(terminator))
            {
                state = default;
            }
            else
            {
                state.Context = CtxMultilineString;
                state.Data = quote;
            }
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            return;
        }

        c.ScanString(quote, quote == '"' ? '\\' : '\0');
        var kind = valueMode ? TokenKind.StringLiteral : QuotedKeyKind(ref c);
        output.Add(new CodeToken(start, c.Pos - start, kind));
    }

    /// <summary>A quoted token in key position is a property when followed by <c>=</c> or <c>.</c>; else a string.</summary>
    private static TokenKind QuotedKeyKind(ref LexerCursor c)
    {
        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        return i < c.Length && (c.Line[i] == '=' || c.Line[i] == '.') ? TokenKind.Property : TokenKind.StringLiteral;
    }

    /// <summary>
    /// Scan a numeric value. Leading <c>+</c>/<c>-</c> sign is consumed, then a hex/octal/binary/decimal
    /// or float run via <see cref="LexerCursor.ScanNumber"/>. A run that does not stop on a value
    /// boundary (whitespace, comma, bracket, comment) is reclassified as <see cref="TokenKind.Default"/>
    /// so RFC 3339 datetimes and odd bare values do not masquerade as numbers.
    /// </summary>
    private static void ScanNumberValue(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        if (c.Current is '+' or '-')
            c.Advance();
        c.ScanNumber();

        if (!c.Eof && c.Current is not (' ' or '\t' or ',' or ']' or '}' or '#'))
        {
            while (!c.Eof && c.Current is not (' ' or '\t' or ',' or ']' or '}' or '#'))
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
        }
        else
        {
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
        }
    }
}
