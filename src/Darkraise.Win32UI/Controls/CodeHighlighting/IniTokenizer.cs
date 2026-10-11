namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Line-oriented INI tokenizer: comment lines (<c>;</c> / <c>#</c>) are comments, a
/// <c>[section]</c> header colours the name as a tag and its brackets as punctuation, a key before
/// <c>=</c> or <c>:</c> is a property with the delimiter as an operator, and the value is a quoted
/// string, a number, a boolean-like constant (<c>true/false/yes/no/on/off</c>), or plain default
/// text, and a trailing <c>;</c> / <c>#</c> introduced by whitespace (outside a quote) is an inline
/// comment. INI has no multi-line constructs, so the carry-state is always reset. Every
/// non-whitespace character is covered by exactly one token.
/// </summary>
public sealed class IniTokenizer : ISyntaxTokenizer
{
    private static readonly HashSet<string> _constants = new(StringComparer.OrdinalIgnoreCase)
    {
        "true",
        "false",
        "yes",
        "no",
        "on",
        "off",
    };

    private static readonly string[] _completionWords = [.. _constants];

    public CodeLanguage Language => CodeLanguage.Ini;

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

        char first = c.Current;

        // A full-line comment: ';' or '#' as the first non-whitespace character.
        if (first == ';' || first == '#')
        {
            int cs = c.Pos;
            c.ScanToEnd();
            output.Add(new CodeToken(cs, c.Pos - cs, TokenKind.Comment));
            state = default;
            return;
        }

        // A section header: [name]. The name is a Tag, the brackets are Punctuation.
        if (first == '[')
        {
            ScanSection(ref c, output);
            EmitRest(ref c, output);
            state = default;
            return;
        }

        // A key/value line: key before '=' or ':', then the value.
        ScanKeyValue(ref c, output);
        state = default;
    }

    private static void ScanSection(ref LexerCursor c, List<CodeToken> output)
    {
        int open = c.Pos;
        c.Advance(); // '['
        output.Add(new CodeToken(open, 1, TokenKind.Punctuation));

        int nameStart = c.Pos;
        while (!c.Eof && c.Current != ']')
            c.Advance();
        if (c.Pos > nameStart)
            output.Add(new CodeToken(nameStart, c.Pos - nameStart, TokenKind.Tag));

        if (!c.Eof && c.Current == ']')
        {
            output.Add(new CodeToken(c.Pos, 1, TokenKind.Punctuation));
            c.Advance();
        }
    }

    private static void ScanKeyValue(ref LexerCursor c, List<CodeToken> output)
    {
        int keyStart = c.Pos;
        while (!c.Eof && c.Current != '=' && c.Current != ':')
            c.Advance();

        if (c.Eof)
        {
            // No delimiter on the line — colour the run as default text.
            if (c.Pos > keyStart)
                EmitValue(c.Line, keyStart, TrimEnd(c.Line, keyStart, c.Pos), output);
            return;
        }

        int keyEnd = TrimEnd(c.Line, keyStart, c.Pos);
        if (keyEnd > keyStart)
            output.Add(new CodeToken(keyStart, keyEnd - keyStart, TokenKind.Property));

        // The '=' or ':' delimiter is an operator.
        output.Add(new CodeToken(c.Pos, 1, TokenKind.Operator));
        c.Advance();

        EmitRest(ref c, output);
    }

    /// <summary>
    /// Emit the remainder of the line (after a delimiter or section header) as a value, splitting off
    /// a trailing inline comment (<c>;</c> / <c>#</c> introduced by whitespace, outside any quote).
    /// </summary>
    private static void EmitRest(ref LexerCursor c, List<CodeToken> output)
    {
        c.SkipWhitespace();
        if (c.Eof)
            return;

        int vs = c.Pos;
        int comment = FindInlineComment(c.Line, vs);
        if (comment < 0)
        {
            c.ScanToEnd();
            EmitValue(c.Line, vs, TrimEnd(c.Line, vs, c.Pos), output);
            return;
        }

        EmitValue(c.Line, vs, TrimEnd(c.Line, vs, comment), output);
        output.Add(new CodeToken(comment, c.Line.Length - comment, TokenKind.Comment));
        c.ScanToEnd();
    }

    /// <summary>
    /// Return the index of a trailing inline comment (a <c>;</c> or <c>#</c> preceded by whitespace
    /// and outside any quoted span) at or after <paramref name="start"/>, or <c>-1</c> if none.
    /// </summary>
    private static int FindInlineComment(string line, int start)
    {
        char quote = '\0';
        for (int i = start; i < line.Length; i++)
        {
            char ch = line[i];
            if (quote != '\0')
            {
                if (ch == quote)
                    quote = '\0';
                continue;
            }

            if (ch == '"' || ch == '\'')
                quote = ch;
            else if ((ch == ';' || ch == '#') && i > start && (line[i - 1] == ' ' || line[i - 1] == '\t'))
                return i;
        }
        return -1;
    }

    /// <summary>Emit one value token classified as string / number / constant / default.</summary>
    private static void EmitValue(string line, int start, int end, List<CodeToken> output)
    {
        if (end <= start)
            return;

        char first = line[start];

        if (first == '"' || first == '\'')
        {
            var c = new LexerCursor(line) { Pos = start };
            c.ScanString(first, '\0');
            int strEnd = Math.Min(c.Pos, end);
            output.Add(new CodeToken(start, strEnd - start, TokenKind.StringLiteral));
            // Any trailing text past a closed quote keeps the default colour.
            if (strEnd < end)
                output.Add(new CodeToken(strEnd, end - strEnd, TokenKind.Default));
            return;
        }

        string text = line.Substring(start, end - start);

        if (_constants.Contains(text))
        {
            output.Add(new CodeToken(start, end - start, TokenKind.Constant));
            return;
        }

        if (IsNumber(text))
        {
            output.Add(new CodeToken(start, end - start, TokenKind.Number));
            return;
        }

        output.Add(new CodeToken(start, end - start, TokenKind.Default));
    }

    /// <summary>Return the index after the last non-whitespace character in <c>[start, end)</c>.</summary>
    private static int TrimEnd(string line, int start, int end)
    {
        int e = end;
        while (e > start && (line[e - 1] == ' ' || line[e - 1] == '\t'))
            e--;
        return e;
    }

    private static bool IsNumber(string s)
    {
        bool anyDigit = false;
        bool dotSeen = false;
        int i = 0;
        if (s.Length > 0 && (s[0] == '-' || s[0] == '+'))
            i = 1;
        for (; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch is >= '0' and <= '9')
                anyDigit = true;
            else if (ch == '.' && !dotSeen)
                dotSeen = true;
            else
                return false;
        }
        return anyDigit;
    }
}
