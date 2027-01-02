using Darkraise.Text.Hyphenation;

namespace Darkraise.Tests.Text.Hyphenation;

public sealed class HyphenatorTests
{
    // Liang's own example, and words as TeX parts them with the same patterns.
    [Theory]
    [InlineData("en", "hyphenation", "hy-phen-ation")]
    [InlineData("en-US", "associate", "as-so-ciate")]
    [InlineData("en", "table", "ta-ble")]
    [InlineData("en-US", "photography", "pho-tog-ra-phy")]
    [InlineData("en-GB", "photography", "pho-to-graphy")]
    [InlineData("en-GB-oxendict", "photography", "pho-to-graphy")]
    [InlineData("en-Latn-AU-x-notes", "photography", "pho-to-graphy")]
    // What follows the x is private and names no country.
    [InlineData("en-x-gb", "photography", "pho-tog-ra-phy")]
    [InlineData("de-AT", "Silbentrennung", "Sil-ben-tren-nung")]
    [InlineData("fr", "l\u2019information", "l\u2019in-for-ma-tion")]
    [InlineData("es", "ferrocarril", "fe-rro-ca-rril")]
    [InlineData("it", "matematica", "ma-te-ma-ti-ca")]
    [InlineData("en", "It is a cat.", "It is a cat.")]
    [InlineData("en", "see example.org/hyphenation", "see example.org/hyphenation")]
    [InlineData("en", "hy\u00ADphenation", "hy-phenation")]
    public void Words_are_parted_by_the_patterns(string language, string text, string expected) =>
        Assert.Equal(expected, Hyphenator.For(language)!.Hyphenate(text).Replace('\u00AD', '-'));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("zh")]
    [InlineData("enx")]
    public void Languages_without_patterns_have_no_hyphenator(string? language) => Assert.Null(Hyphenator.For(language));

    [Theory]
    [InlineData("da de el en en-gb es et fr it la lt nl nb nn no pl pt sk sl uk")]
    public void Every_language_can_be_read(string languages)
    {
        foreach (string language in languages.Split(' '))
            Assert.NotNull(Hyphenator.For(language));
    }

    [Fact]
    public void A_text_without_places_is_the_same_text()
    {
        const string text = "a b c 1234567890 \u4E2D\u6587";
        Assert.Same(text, Hyphenator.For("en")!.Hyphenate(text));
    }
}
