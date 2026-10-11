namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// A forward cursor over a single line of source text. Tokenizers create one per
/// <see cref="ISyntaxTokenizer.Tokenize"/> call and advance it with the scan helpers, recording
/// a <see cref="CodeToken"/> from a saved <see cref="Pos"/> after each construct. Mutating
/// methods operate on the cursor in place; keep it in a local <c>var</c> so the mutations stick.
/// </summary>
public struct LexerCursor(string line)
{
    /// <summary>The line being scanned.</summary>
    public string Line { get; } = line;

    /// <summary>Current offset into <see cref="Line"/>.</summary>
    public int Pos { get; set; }

    /// <summary>Number of characters in the line.</summary>
    public readonly int Length => Line.Length;

    /// <summary>True when the cursor has reached the end of the line.</summary>
    public readonly bool Eof => Pos >= Line.Length;

    /// <summary>The character at the cursor, or <c>'\0'</c> at end of line.</summary>
    public readonly char Current => Pos < Line.Length ? Line[Pos] : '\0';

    /// <summary>The character <paramref name="ahead"/> positions past the cursor, or <c>'\0'</c>.</summary>
    public readonly char Peek(int ahead = 1)
    {
        int i = Pos + ahead;
        return (uint)i < (uint)Line.Length ? Line[i] : '\0';
    }

    /// <summary>Advance the cursor by <paramref name="n"/> characters (clamped to end of line).</summary>
    public void Advance(int n = 1) => Pos = Math.Min(Pos + n, Line.Length);

    /// <summary>True when the text at the cursor begins with <paramref name="s"/>.</summary>
    public readonly bool StartsWith(string s, bool ignoreCase = false)
    {
        if (Pos + s.Length > Line.Length)
            return false;
        return string.Compare(
                Line,
                Pos,
                s,
                0,
                s.Length,
                ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
            ) == 0;
    }

    /// <summary>If the text at the cursor begins with <paramref name="s"/>, consume it and return true.</summary>
    public bool TryConsume(string s, bool ignoreCase = false)
    {
        if (!StartsWith(s, ignoreCase))
            return false;
        Pos += s.Length;
        return true;
    }

    /// <summary>Skip spaces and tabs. Returns the number of characters skipped.</summary>
    public int SkipWhitespace()
    {
        int start = Pos;
        while (Pos < Line.Length && (Line[Pos] == ' ' || Line[Pos] == '\t'))
            Pos++;
        return Pos - start;
    }

    /// <summary>
    /// Scan an identifier starting at the cursor (assumes <see cref="IsIdentifierStart"/> is true at
    /// <see cref="Pos"/>). Advances past all identifier characters and returns the scanned text.
    /// </summary>
    public string ScanIdentifier()
    {
        int start = Pos;
        Pos++; // first char already validated by caller
        while (Pos < Line.Length && IsIdentifierPart(Line[Pos]))
            Pos++;
        return Line.Substring(start, Pos - start);
    }

    /// <summary>
    /// Scan a numeric literal at the cursor: decimal/hex (<c>0x</c>)/binary (<c>0b</c>) integers,
    /// floats with <c>.</c>, exponents (<c>e/E ± digits</c>), digit separators (<c>_</c>), and a
    /// trailing type-suffix run of letters (<c>f</c>, <c>L</c>, <c>UL</c>, <c>px</c>, …). Advances the cursor.
    /// </summary>
    public void ScanNumber()
    {
        if (Current == '0' && (Peek() is 'x' or 'X'))
        {
            Advance(2);
            while (!Eof && (Uri.IsHexDigit(Current) || Current == '_'))
                Advance();
        }
        else if (Current == '0' && (Peek() is 'b' or 'B'))
        {
            Advance(2);
            while (!Eof && (Current is '0' or '1' or '_'))
                Advance();
        }
        else
        {
            while (!Eof && (IsDigit(Current) || Current == '_'))
                Advance();
            if (Current == '.' && IsDigit(Peek()))
            {
                Advance();
                while (!Eof && (IsDigit(Current) || Current == '_'))
                    Advance();
            }
            if (Current is 'e' or 'E')
            {
                int save = Pos;
                Advance();
                if (Current is '+' or '-')
                    Advance();
                if (IsDigit(Current))
                    while (!Eof && IsDigit(Current))
                        Advance();
                else
                    Pos = save; // not an exponent after all
            }
        }
        // Type / unit suffix (1.0f, 100L, 16px, 50%).
        while (!Eof && (char.IsLetter(Current) || Current == '%'))
            Advance();
    }

    /// <summary>
    /// Scan a single-line delimited string. The cursor must sit on the opening
    /// <paramref name="quote"/>; consumes it, the body (honouring <paramref name="escape"/>), and the
    /// closing quote. Returns true if the string closed on this line, false if it ran to end of line
    /// (unterminated — caller may treat as a multi-line carry).
    /// </summary>
    public bool ScanString(char quote, char escape = '\\')
    {
        Advance(); // opening quote
        while (!Eof)
        {
            char ch = Current;
            if (escape != '\0' && ch == escape)
            {
                Advance(2); // escape + escaped char
                continue;
            }
            Advance();
            if (ch == quote)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Advance until <paramref name="terminator"/> is found, consuming it. Returns true if found on
    /// this line, false if the cursor reached end of line first (construct continues). Used for block
    /// comments and multi-line strings.
    /// </summary>
    public bool ScanUntil(string terminator)
    {
        while (!Eof)
        {
            if (StartsWith(terminator))
            {
                Pos += terminator.Length;
                return true;
            }
            Pos++;
        }
        return false;
    }

    /// <summary>Advance to the end of the line (used for line comments / shebangs).</summary>
    public void ScanToEnd() => Pos = Line.Length;

    // ── Character classes ──

    public static bool IsDigit(char c) => c is >= '0' and <= '9';

    public static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_' || c == '$';

    public static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$';
}
