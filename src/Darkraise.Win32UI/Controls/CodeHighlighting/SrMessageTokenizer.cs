namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Space Rangers message text: the prose a dialog message, answer or ether message carries, which is
/// NOT script code even though the editor showing it is a code buffer.
/// <para>
/// Only two things in it are markup rather than words. A tag in angle brackets — <c>&lt;Player&gt;</c>,
/// <c>&lt;Name(playerStar)&gt;</c>, <c>&lt;clr&gt;</c> — is substituted by the game at run time, and a
/// quoted run is a literal the text table extracts. Everything else is a sentence and is left in the
/// default colour, which is the point: colouring prose by SrScript's rules paints ordinary words as
/// identifiers and turns the message into noise.
/// </para>
/// </summary>
public sealed class SrMessageTokenizer : ISyntaxTokenizer
{
    public CodeLanguage Language => CodeLanguage.SrMessage;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (string.IsNullOrEmpty(line))
            return;

        int i = 0;
        while (i < line.Length)
        {
            char ch = line[i];

            // A tag runs to its closing bracket ON THIS LINE. An unclosed '<' is a less-than sign in a
            // sentence, not the start of a tag that swallows the rest of the paragraph.
            if (ch == '<')
            {
                int close = line.IndexOf('>', i + 1);
                if (close > i)
                {
                    output.Add(new CodeToken(i, close - i + 1, TokenKind.Tag));
                    i = close + 1;
                    continue;
                }
            }

            if (ch == '"')
            {
                int close = line.IndexOf('"', i + 1);
                int end = close > i ? close + 1 : line.Length;
                output.Add(new CodeToken(i, end - i, TokenKind.StringLiteral));
                i = end;
                continue;
            }

            // Step over the current character before scanning. Reaching here on a '<' means it opened
            // no tag, and a scan that stopped at the very delimiter it started on would emit a
            // zero-length token and never advance.
            int start = i;
            i++;
            while (i < line.Length && line[i] != '<' && line[i] != '"')
                i++;
            output.Add(new CodeToken(start, i - start, TokenKind.Default));
        }
    }
}
