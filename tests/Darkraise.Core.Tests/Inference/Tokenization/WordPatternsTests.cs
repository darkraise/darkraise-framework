using System.Text.RegularExpressions;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Tokenization;

/// <summary>Compares the patterns, which are written by hand, with the regular expressions that they stand for.</summary>
public sealed class WordPatternsTests
{
    private const string Endings = @"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|";
    private const string Rest = @"| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";
    private const string WithMarks =
        @"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?[\p{L}\p{M}]+|\p{N}| ?[^\s\p{L}\p{M}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";

    private const string Gpt2 = @"'s|'t|'re|'ve|'m|'ll|'d| ?\p{L}+| ?\p{N}+| ?[^\s\p{L}\p{N}]+|\s+(?!\S)|\s+";

    private const string Hunyuan =
        "[!\"#$%&'()*+,\\-./:;<=>?@\\[\\\\\\]^_`{|}~][A-Za-z]+"
        + @"|[^\r\n\p{L}\p{P}\p{S}]?[\p{L}\p{M}]+| ?[\p{P}\p{S}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";

    private static readonly string[] Characters =
    [
        .. " \t\r\n\v\u0085\u00A0\u2003\u2028'’!$+№|~<>«-_09²½Ⅷ٣aszSTREVMLDйёЙſßあ漢가".Select(c => c.ToString()),
        "\u0301",
        "\u0903",
        "\u200B",
        "\0",
        "\uE000",
        "\u0378",
        "'s",
        "'LL",
        "'re",
        "  ",
        "\r\n",
    ];

    // The platform's own pattern of a letter knows nothing of a surrogate pair, so there is none here.
    [Theory]
    [InlineData(Gpt2, null)]
    [InlineData(Endings + @"\p{N}" + Rest, Endings + @"\p{N}" + Rest)]
    [InlineData(Endings + @"\p{N}{1,3}" + Rest, Endings + @"\p{N}{1,3}" + Rest)]
    [InlineData(WithMarks, WithMarks)]
    [InlineData(Hunyuan, Hunyuan)]
    [InlineData(@"\p{N}{1,3}", @"\p{N}{1,3}")]
    [InlineData(@"\p{N}", @"\p{N}")]
    [InlineData("[一-龥\u3040-\u309F\u30A0-\u30FF]+", "[一-龥\u3040-\u309F\u30A0-\u30FF]+")]
    public void EachPattern_CutsLikeItsRegularExpression(string regex, string? name)
    {
        WordPattern pattern = name is null ? WordPatterns.Gpt2 : WordPatterns.Find(name)!;
        PatternSplitter splitter = new(pattern);
        // Here the long s is no form of an s, and no other character is affected.
        Regex expected = new(regex.Replace("'s|'t|'re", "'s|'ſ|'t|'re"), RegexOptions.CultureInvariant);
        if (name is null)
            expected = new Regex(regex, RegexOptions.CultureInvariant);
        Random random = new(18);
        for (int round = 0; round < 5_000; round++)
        {
            string text = string.Concat(
                Enumerable.Range(0, random.Next(1, 12)).Select(_ => Characters[random.Next(Characters.Length)])
            );
            WordList words = new();
            splitter.Split(PlacedCharacter.Read(text, 0, text.Length).ToArray(), words, default);

            List<string> parts = [];
            int end = 0;
            foreach (Match match in expected.Matches(text))
            {
                if (match.Index > end)
                    parts.Add(text[end..match.Index]);
                parts.Add(match.Value);
                end = match.Index + match.Length;
            }

            if (end < text.Length)
                parts.Add(text[end..]);
            Assert.Equal(parts, Enumerable.Range(0, words.Count).Select(i => text[words[i][0].Start..words[i][^1].End]));
        }
    }

    [Fact]
    public void Find_KnowsAPatternByItsTextAlone()
    {
        Assert.NotNull(WordPatterns.Find(Hunyuan.Replace(@"\r", "\r").Replace(@"\n", "\n")));
        Assert.Null(WordPatterns.Find(Endings + @"\p{N}{1,4}" + Rest));
        Assert.Null(WordPatterns.Find(""));
    }
}
