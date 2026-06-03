namespace Darkraise.Tests.Win32UI.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Shared helpers for tokenizer tests. Mirrors how <c>CodeDisplay</c> drives a tokenizer:
/// one line at a time, threading <see cref="TokenizerState"/> from each line to the next.
/// </summary>
internal static class Tok
{
    public static string[] SplitLines(string code) => code.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');

    /// <summary>Tokenize a whole document, returning one token list per line (state threaded line-to-line).</summary>
    public static List<CodeToken>[] Document(CodeLanguage lang, string code)
    {
        var tokenizer = SyntaxTokenizers.For(lang);
        var lines = SplitLines(code);
        var result = new List<CodeToken>[lines.Length];
        var state = default(TokenizerState);
        for (int i = 0; i < lines.Length; i++)
        {
            var toks = new List<CodeToken>();
            tokenizer.Tokenize(lines[i], ref state, toks);
            result[i] = toks;
        }
        return result;
    }

    /// <summary>Tokenize a single line from a neutral start state.</summary>
    public static List<CodeToken> Line(CodeLanguage lang, string line)
    {
        var toks = new List<CodeToken>();
        var state = default(TokenizerState);
        SyntaxTokenizers.For(lang).Tokenize(line, ref state, toks);
        return toks;
    }

    /// <summary>Kind of the token covering the first occurrence of <paramref name="fragment"/> on a single line.</summary>
    public static TokenKind KindOf(CodeLanguage lang, string line, string fragment)
    {
        int idx = line.IndexOf(fragment, StringComparison.Ordinal);
        Assert.True(idx >= 0, $"fragment '{fragment}' not found in line: {line}");
        foreach (var t in Line(lang, line))
            if (t.Start <= idx && idx < t.End)
                return t.Kind;
        Assert.Fail($"[{lang}] no token covers '{fragment}' (offset {idx}) in: {line}");
        return TokenKind.Default;
    }

    /// <summary>Kind of the token covering <paramref name="fragment"/> on a specific line of a document.</summary>
    public static TokenKind KindInDoc(CodeLanguage lang, string code, int lineIndex, string fragment)
    {
        var doc = Document(lang, code);
        var lines = SplitLines(code);
        int idx = lines[lineIndex].IndexOf(fragment, StringComparison.Ordinal);
        Assert.True(idx >= 0, $"fragment '{fragment}' not on line {lineIndex}: {lines[lineIndex]}");
        foreach (var t in doc[lineIndex])
            if (t.Start <= idx && idx < t.End)
                return t.Kind;
        Assert.Fail($"[{lang}] no token covers '{fragment}' on line {lineIndex}: {lines[lineIndex]}");
        return TokenKind.Default;
    }

    /// <summary>
    /// Assert the structural invariants every tokenizer must honour: tokens are in-bounds, non-empty,
    /// ordered and non-overlapping, and every non-whitespace character is covered by some token.
    /// </summary>
    public static void AssertInvariants(CodeLanguage lang, string code)
    {
        var tokenizer = SyntaxTokenizers.For(lang);
        var lines = SplitLines(code);
        var state = default(TokenizerState);
        foreach (var line in lines)
        {
            var toks = new List<CodeToken>();
            tokenizer.Tokenize(line, ref state, toks);

            int prevEnd = 0;
            foreach (var t in toks)
            {
                Assert.True(
                    t.Start >= 0 && t.End <= line.Length,
                    $"[{lang}] token out of bounds (start={t.Start}, len={t.Length}, lineLen={line.Length}) in: {line}"
                );
                Assert.True(t.Length > 0, $"[{lang}] zero-length token at {t.Start} in: {line}");
                Assert.True(
                    t.Start >= prevEnd,
                    $"[{lang}] overlapping/unordered token at {t.Start} (prevEnd={prevEnd}) in: {line}"
                );
                prevEnd = t.End;
            }

            for (int i = 0; i < line.Length; i++)
            {
                if (char.IsWhiteSpace(line[i]))
                    continue;
                bool covered = false;
                foreach (var t in toks)
                {
                    if (t.Start <= i && i < t.End)
                    {
                        covered = true;
                        break;
                    }
                }
                Assert.True(covered, $"[{lang}] non-whitespace char '{line[i]}' at {i} not covered by any token in: {line}");
            }
        }
    }
}
