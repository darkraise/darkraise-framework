namespace Darkraise.Win32UI.Tests.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Structural invariants that EVERY tokenizer must satisfy, exercised over realistic samples and
/// adversarial edge cases. These catch crashes, coverage gaps, overlaps, and runaway loops without
/// asserting any language-specific colouring.
/// </summary>
public class TokenizerInvariantTests
{
    private static readonly string[] Adversarial =
    [
        "", // empty line
        "   ", // whitespace only
        "\t\t\t", // tabs only
        "}{)(][", // stray punctuation
        "\"unterminated string", // unterminated double quote
        "'unterminated char", // unterminated single quote
        "/* unterminated block", // unterminated block comment
        "`unterminated template", // unterminated backtick
        "a", // single identifier char
        "1", // single digit
        "@#%^&", // stray symbols
        "x\ty\tz", // interior tabs
        "café — naïve 中文 🎉", // unicode incl. surrogate pair
        "/", // lone slash (regex vs divide ambiguity)
        "//", // empty line comment
        new string('x', 4000), // very long identifier
        new string('}', 2000), // very long punctuation run
    ];

    // Multi-line constructs with an EMPTY interior line — exercises the continuation-emit path
    // when the carried line has no characters (a classic zero-length-token trap).
    private static readonly (CodeLanguage Lang, string Code)[] MultiLineEdge =
    [
        (CodeLanguage.CSharp, "/* a\n\nb */"),
        (CodeLanguage.CSharp, "var s = @\"a\n\nb\";"),
        (CodeLanguage.JavaScript, "/* a\n\nb */"),
        (CodeLanguage.JavaScript, "const t = `a\n\nb`;"),
        (CodeLanguage.TypeScript, "/* a\n\nb */"),
        (CodeLanguage.TypeScript, "const t = `a\n\nb`;"),
        (CodeLanguage.Json, "/* a\n\nb */"),
        (CodeLanguage.Sql, "/* a\n\nb */"),
        (CodeLanguage.Css, "/* a\n\nb */"),
        (CodeLanguage.Python, "x = \"\"\"a\n\nb\"\"\""),
        (CodeLanguage.Xml, "<!-- a\n\nb -->"),
        (CodeLanguage.Xml, "<![CDATA[a\n\nb]]>"),
        (CodeLanguage.Xml, "<?xml\n\n?>"),
        (CodeLanguage.Xml, "<!DOCTYPE\n\n>"),
        (CodeLanguage.Bash, "echo 'a\n\nb'"),
        (CodeLanguage.Bash, "echo \"a\n\nb\""),
    ];

    public static IEnumerable<object[]> Corpus()
    {
        foreach (var (lang, code) in TokenizerSamples.All)
            yield return [lang, code];

        foreach (CodeLanguage lang in Enum.GetValues<CodeLanguage>())
        foreach (var code in Adversarial)
            yield return [lang, code];

        foreach (var (lang, code) in MultiLineEdge)
            yield return [lang, code];
    }

    // Async + Timeout so a tokenizer that fails to advance surfaces as a failure instead of
    // hanging the whole run (xUnit only honours Timeout on async tests).
    [Theory(Timeout = 15000)]
    [MemberData(nameof(Corpus), DisableDiscoveryEnumeration = true)]
    public async Task Tokenization_HoldsInvariants(CodeLanguage lang, string code) =>
        await Task.Run(() => Tok.AssertInvariants(lang, code), TestContext.Current.CancellationToken);

    [Fact]
    public void EveryLanguage_HasARegisteredTokenizer()
    {
        foreach (CodeLanguage lang in Enum.GetValues<CodeLanguage>())
        {
            var tokenizer = SyntaxTokenizers.For(lang);
            Assert.NotNull(tokenizer);
            // Xml and Html intentionally share the markup tokenizer; otherwise the
            // registered tokenizer should report the language it was asked for.
            if (lang != CodeLanguage.Html)
                Assert.Equal(lang, tokenizer.Language);
        }
    }
}
