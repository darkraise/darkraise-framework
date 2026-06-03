namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>No-op tokenizer: renders the whole line in the default foreground colour.</summary>
public sealed class PlainTextTokenizer : ISyntaxTokenizer
{
    public CodeLanguage Language => CodeLanguage.PlainText;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        if (line.Length > 0)
            output.Add(new CodeToken(0, line.Length, TokenKind.Default));
    }
}
