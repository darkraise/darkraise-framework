using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Tests;

// Which characters are given to the emoji font: the emoji that U+FE0F, a skin tone or another emoji joined to them asks to
// have shown as such, each with all it joins.
public sealed class ShapedTextEmojiTests
{
    [Theory]
    [InlineData("1\uFE0F\u20E3", 0, 3)]
    [InlineData("a\u26A0\uFE0Fb", 1, 2)]
    [InlineData("\u2764\uFE0F", 0, 2)]
    [InlineData("\U0001F3F3\uFE0F\u200D\U0001F308", 0, 6)]
    [InlineData("\U0001F469\u200D\u2764\uFE0F\u200D\U0001F468", 0, 8)]
    [InlineData("\U0001F441\uFE0F\u200D\U0001F5E8\uFE0F", 0, 7)]
    [InlineData("a\u261D\U0001F3FD", 1, 3)]
    [InlineData("\U0001F575\U0001F3FD\u200D\u2640", 0, 6)]
    [InlineData("\u2764\u200D\U0001F525", 0, 4)]
    public void An_emoji_is_found_with_all_it_joins(string text, int start, int length) =>
        Assert.Equal((start, length), Assert.Single(EmojiSequences.Find(text)));

    [Fact]
    public void Every_keycap_of_a_text_is_found() =>
        Assert.Equal([(0, 3), (4, 3)], EmojiSequences.Find("1\uFE0F\u20E3 2\uFE0F\u20E3"));

    // U+FE0E asks for the text's own look, and U+2713 is a check mark but no emoji.
    [Theory]
    [InlineData("12 #*")]
    [InlineData("\u2764")]
    [InlineData("\u2764\uFE0E")]
    [InlineData("\u2713\uFE0F")]
    [InlineData("1\u200D2 \u2764\u200D")]
    [InlineData("\U0001F30D")]
    [InlineData("a\uFE0F")]
    [InlineData("\uFE0F")]
    public void Text_that_does_not_ask_for_an_emoji_keeps_its_font(string text) => Assert.Empty(EmojiSequences.Find(text));
}
