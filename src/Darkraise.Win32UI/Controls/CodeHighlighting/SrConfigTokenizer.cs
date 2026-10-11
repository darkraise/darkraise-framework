namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Tokenizer for Space Rangers config/data text: the decrypted DAT / CFG tree format
/// (<c>Section ^{ ... }</c> sections with <c>Key=Value</c> leaves), plain key=value config
/// lines (CFG, INSTALL/structured txt), and freeform description text. Section names are typed,
/// keys are properties, the <c>=</c> is an operator, values are numbers or strings. Embedded SR
/// colour tags render the wrapped text in colour anywhere on a line: <c>&lt;clr&gt;…&lt;clrEnd&gt;</c>
/// in orange and <c>&lt;color=r,g,b&gt;…&lt;/color&gt;</c> in that RGB. Every non-whitespace
/// character is covered by a token (no gaps, no overlaps).
/// </summary>
public sealed class SrConfigTokenizer : ISyntaxTokenizer
{
    [ThemeExempt(
        "content color, not chrome — reproduces Space Rangers' own <clr> markup orange (fixed reference "
            + "rendering of game data, the same class as the SyntaxTheme bracket-rainbow exemption); theming it "
            + "would misrender game content"
    )]
    private static readonly Color ClrOrange = new(255, 165, 0);

    public CodeLanguage Language => CodeLanguage.SrConfig;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        int end = line.Length;
        var c = new LexerCursor(line);

        while (true)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;
            char ch = c.Current;

            // Comment to end of line (some CFG/INSTALL files use ';' or '//').
            if (ch == ';' || (ch == '/' && c.Peek() == '/'))
            {
                int cs = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(cs, c.Pos - cs, TokenKind.Comment));
                break;
            }

            // Structural punctuation: braces and the ^ / ~ sort markers (each its own token).
            if (ch is '{' or '}' or '^' or '~')
            {
                int ps = c.Pos;
                c.Advance();
                output.Add(new CodeToken(ps, 1, TokenKind.Punctuation));
                continue;
            }

            // SR tag anywhere on the line (colour tags + bonus markers in description text).
            if (ch == '<')
            {
                if (IsTagStart(line, c.Pos, end))
                {
                    int after = TryScanTag(line, c.Pos, end, output);
                    c.Advance(after - c.Pos);
                }
                else
                {
                    output.Add(new CodeToken(c.Pos, 1, TokenKind.Default));
                    c.Advance();
                }
                continue;
            }

            // '=' operator followed by the rest of the line as the value.
            if (ch == '=')
            {
                int eq = c.Pos;
                c.Advance();
                output.Add(new CodeToken(eq, 1, TokenKind.Operator));
                c.SkipWhitespace();
                if (!c.Eof)
                {
                    int vs = c.Pos;
                    c.ScanToEnd();
                    EmitValue(line, vs, c.Pos, output);
                }
                break;
            }

            // A name/word run: up to whitespace, a structural delimiter, or a tag start.
            int nameStart = c.Pos;
            while (
                !c.Eof
                && c.Current is not ('=' or ' ' or '\t' or '{' or '}' or '^' or '~' or ';' or '<')
                && !(c.Current == '/' && c.Peek() == '/')
            )
            {
                c.Advance();
            }
            int nameLen = c.Pos - nameStart;
            if (nameLen == 0)
            {
                // Defensive: never stall — consume one char as Default.
                output.Add(new CodeToken(c.Pos, 1, TokenKind.Default));
                c.Advance();
                continue;
            }

            // Classify by what follows (key before '=', section name before '{'/'^'/'~').
            c.SkipWhitespace();
            var kind =
                !c.Eof && c.Current == '='
                    ? SyntaxTokenizers.IsKnownName(CodeLanguage.SrConfig, line.Substring(nameStart, nameLen))
                        ? TokenKind.Builtin
                        : TokenKind.Property
                    : !c.Eof && c.Current is '{' or '^' or '~'
                        ? TokenKind.Type
                        : TokenKind.Default;
            output.Add(new CodeToken(nameStart, nameLen, kind));
        }

        state = default;
    }

    private static bool IsNumeric(string s)
    {
        bool anyDigit = false;
        foreach (var ch in s)
        {
            if (ch is >= '0' and <= '9')
                anyDigit = true;
            else if (ch is not ('-' or '+' or '.' or ',' or ' ' or 'e' or 'E'))
                return false;
        }
        return anyDigit;
    }

    /// <summary>Emit a value span — a single number/string token, or tag-aware sub-tokens.</summary>
    private static void EmitValue(string line, int start, int end, List<CodeToken> output)
    {
        if (IndexOf(line, start, end, "<") < 0)
        {
            string val = line.Substring(start, end - start);
            output.Add(new CodeToken(start, end - start, IsNumeric(val) ? TokenKind.Number : TokenKind.StringLiteral));
            return;
        }

        int textStart = start;
        int i = start;
        void Flush(int upto)
        {
            if (upto > textStart)
                output.Add(new CodeToken(textStart, upto - textStart, TokenKind.StringLiteral));
        }
        while (i < end)
        {
            if (line[i] == '<' && IsTagStart(line, i, end))
            {
                Flush(i);
                i = TryScanTag(line, i, end, output);
                textStart = i;
                continue;
            }
            i++;
        }
        Flush(end);
    }

    /// <summary>
    /// Emit tokens for an SR tag at <paramref name="start"/> (assumes <see cref="IsTagStart"/>): colour
    /// tags colour their wrapped text (markers as punctuation); bonus markers (<c>&lt;bonHull&gt;</c>) are
    /// a single coloured token. Returns the position after the tag; an unclosed colour tag colours to EOL.
    /// </summary>
    private static int TryScanTag(string line, int start, int end, List<CodeToken> output)
    {
        if (StartsWith(line, start, end, "<clr>"))
        {
            output.Add(new CodeToken(start, 5, TokenKind.Punctuation)); // "<clr>"
            int innerStart = start + 5;
            int close = IndexOf(line, innerStart, end, "<clrEnd>");
            int innerEnd = close < 0 ? end : close;
            if (innerEnd > innerStart)
                output.Add(new CodeToken(innerStart, innerEnd - innerStart, TokenKind.Default, ClrOrange));
            if (close < 0)
                return end;
            output.Add(new CodeToken(close, 8, TokenKind.Punctuation)); // "<clrEnd>"
            return close + 8;
        }

        if (TryParseColorOpen(line, start, end, out int tagLen, out var rgb))
        {
            output.Add(new CodeToken(start, tagLen, TokenKind.Punctuation)); // "<color=r,g,b>"
            int innerStart = start + tagLen;
            int close = IndexOf(line, innerStart, end, "</color>");
            int innerEnd = close < 0 ? end : close;
            if (innerEnd > innerStart)
                output.Add(new CodeToken(innerStart, innerEnd - innerStart, TokenKind.Default, rgb));
            if (close < 0)
                return end;
            output.Add(new CodeToken(close, 8, TokenKind.Punctuation)); // "</color>"
            return close + 8;
        }

        if (TryBonusTag(line, start, end, out int bonLen))
        {
            // Self-closing stat marker, e.g. <bonHull>, <bonRadar>, <bonSkill1>.
            output.Add(new CodeToken(start, bonLen, TokenKind.Annotation));
            return start + bonLen;
        }

        return start; // not an SR tag (caller emits a lone '<')
    }

    private static bool IsTagStart(string line, int i, int end) =>
        StartsWith(line, i, end, "<clr>") || TryParseColorOpen(line, i, end, out _, out _) || TryBonusTag(line, i, end, out _);

    /// <summary>
    /// Match a self-closing bonus tag: literal lowercase <c>&lt;bon</c> + an uppercase letter + word
    /// characters + <c>&gt;</c> (e.g. <c>&lt;bonHull&gt;</c>). The uppercase-letter requirement excludes
    /// non-stat tokens like <c>&lt;Bonus&gt;</c> and <c>&lt;bonuses&gt;</c>.
    /// </summary>
    private static bool TryBonusTag(string line, int start, int end, out int len)
    {
        len = 0;
        const string prefix = "<bon";
        if (
            start + prefix.Length > end
            || string.Compare(line, start, prefix, 0, prefix.Length, System.StringComparison.Ordinal) != 0
        )
            return false;
        int p = start + prefix.Length;
        if (p >= end || line[p] is not (>= 'A' and <= 'Z'))
            return false;
        p++;
        while (p < end && (char.IsLetterOrDigit(line[p]) || line[p] == '_'))
            p++;
        if (p >= end || line[p] != '>')
            return false;
        len = p + 1 - start;
        return true;
    }

    private static bool StartsWith(string line, int i, int end, string tag) =>
        i + tag.Length <= end && string.Compare(line, i, tag, 0, tag.Length, System.StringComparison.OrdinalIgnoreCase) == 0;

    private static int IndexOf(string line, int from, int end, string tag)
    {
        int limit = end - tag.Length;
        for (int i = from; i <= limit; i++)
            if (string.Compare(line, i, tag, 0, tag.Length, System.StringComparison.OrdinalIgnoreCase) == 0)
                return i;
        return -1;
    }

    /// <summary>Parse <c>&lt;color=r,g,b&gt;</c> at <paramref name="i"/>; on success returns its length + colour.</summary>
    private static bool TryParseColorOpen(string line, int i, int end, out int tagLen, out Color color)
    {
        tagLen = 0;
        color = default;
        const string prefix = "<color=";
        if (!StartsWith(line, i, end, prefix))
            return false;
        int p = i + prefix.Length;
        if (!ReadByte(line, ref p, end, out int r) || p >= end || line[p] != ',')
            return false;
        p++;
        if (!ReadByte(line, ref p, end, out int g) || p >= end || line[p] != ',')
            return false;
        p++;
        if (!ReadByte(line, ref p, end, out int b) || p >= end || line[p] != '>')
            return false;
        p++;
        tagLen = p - i;
        color = new Color((byte)r, (byte)g, (byte)b);
        return true;
    }

    private static bool ReadByte(string line, ref int p, int end, out int val)
    {
        val = 0;
        int startP = p;
        while (p < end && line[p] is >= '0' and <= '9')
        {
            val = val * 10 + (line[p] - '0');
            if (val > 255)
                val = 255;
            p++;
        }
        return p > startP;
    }
}
