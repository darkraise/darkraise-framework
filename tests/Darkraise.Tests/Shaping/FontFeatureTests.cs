using Darkraise.Text.Shaping;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// <see cref="FontFeature.TryParse"/> reads features as HarfBuzz's <c>hb_feature_from_string</c> does, CSS's forms
/// included, and refuses anything else, so untrusted strings can be passed to it (text shaping plan D5).
/// </summary>
public sealed class FontFeatureTests
{
    [Theory]
    [InlineData("kern", "kern", 1u, 0, FontFeature.GlobalEnd)]
    [InlineData("+kern", "kern", 1u, 0, FontFeature.GlobalEnd)]
    [InlineData("-liga", "liga", 0u, 0, FontFeature.GlobalEnd)]
    [InlineData("liga=0", "liga", 0u, 0, FontFeature.GlobalEnd)]
    [InlineData("liga=off", "liga", 0u, 0, FontFeature.GlobalEnd)]
    [InlineData("liga=ON", "liga", 1u, 0, FontFeature.GlobalEnd)]
    [InlineData("aalt=2", "aalt", 2u, 0, FontFeature.GlobalEnd)]
    [InlineData("\"liga\" 0", "liga", 0u, 0, FontFeature.GlobalEnd)]
    [InlineData("'swsh' 2", "swsh", 2u, 0, FontFeature.GlobalEnd)]
    [InlineData("  kern  ", "kern", 1u, 0, FontFeature.GlobalEnd)]
    [InlineData("kern[3:5]", "kern", 1u, 3, 5)]
    [InlineData("kern[3]", "kern", 1u, 3, 4)]
    [InlineData("kern[:5]", "kern", 1u, 0, 5)]
    [InlineData("kern[3:]", "kern", 1u, 3, FontFeature.GlobalEnd)]
    [InlineData("kern[3;5]", "kern", 1u, 3, 5)]
    [InlineData("aalt[3:5]=2", "aalt", 2u, 3, 5)]
    [InlineData("-kern[0:-1]", "kern", 0u, 0, FontFeature.GlobalEnd)]
    [InlineData("ss1", "ss1 ", 1u, 0, FontFeature.GlobalEnd)]
    [InlineData("aalt=-1", "aalt", uint.MaxValue, 0, FontFeature.GlobalEnd)]
    public void Valid_strings_parse_as_HarfBuzz_reads_them(string text, string tag, uint value, int start, int end)
    {
        Assert.True(FontFeature.TryParse(text, out FontFeature feature));
        Assert.Equal(new FontFeature(tag, value, start, end), feature);
        Assert.Equal(feature, FontFeature.Parse(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("kernx")]
    [InlineData("liga=")]
    [InlineData("liga=maybe")]
    [InlineData("'lig' 1")]
    [InlineData("\"liga 1")]
    [InlineData("[1:2]")]
    [InlineData("kern[1:2")]
    [InlineData("kern[5:3]")]
    [InlineData("l\u00EFga")]
    [InlineData("li\tga")]
    [InlineData("liga=99999999999")]
    public void Malformed_strings_are_refused(string text)
    {
        Assert.False(FontFeature.TryParse(text, out FontFeature feature));
        Assert.Equal(default, feature);
        Assert.Throws<FormatException>(() => FontFeature.Parse(text));
    }

    [Fact]
    public void Strings_over_128_characters_are_refused_unread()
    {
        string padded = "kern" + new string(' ', 125);
        Assert.False(FontFeature.TryParse(padded, out _));
        Assert.True(FontFeature.TryParse(padded[..128], out _));
        Assert.False(FontFeature.TryParse(null, out _));
    }

    [Fact]
    public void The_constructor_checks_its_arguments()
    {
        Assert.Throws<ArgumentException>(() => new FontFeature(""));
        Assert.Throws<ArgumentException>(() => new FontFeature("kernx"));
        Assert.Throws<ArgumentException>(() => new FontFeature("k\u00E9rn"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FontFeature("kern", 1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FontFeature("kern", 1, 5, 3));
        Assert.True(new FontFeature("kern").IsGlobal);
        Assert.False(new FontFeature("kern", 1, 0, 10).IsGlobal);
        Assert.Equal("ss1 ", new FontFeature("ss1").Tag);
    }
}
