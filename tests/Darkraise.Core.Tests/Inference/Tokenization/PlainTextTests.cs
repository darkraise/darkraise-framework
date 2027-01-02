using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Tokenization;

public sealed class PlainTextTests
{
    [Theory]
    [InlineData("He didn't go.", "He|didn't|go|.")]
    [InlineData("rock'n'roll 'so'", "rock'n|'|roll|'|so|'")]
    [InlineData("a_b2 \u00BD \u4E00\u4E8C-x", "a_b2|\u00BD|\u4E00\u4E8C|-|x")]
    [InlineData("\u0437\u0430\u0301\u043C\u043E\u043A \u0301", "\u0437\u0430\u0301\u043C\u043E\u043A|\u0301")]
    [InlineData("a\u00A0b\u2003c\u0085d\u001Ce", "a|b|c|d|e")]
    [InlineData("\U0001F600\U0001D400!?", "\U0001F600|\U0001D400|!|?")]
    [InlineData(" ", "")]
    public void Words_are_found_as_the_published_models_want_them(string text, string expected)
    {
        Assert.Equal(expected, string.Join('|', WordScanner.Scan(text).Select(word => text[word.Start..word.End])));
    }

    [Fact]
    public void Half_of_a_surrogate_pair_is_a_character_of_its_own()
    {
        string text = "a" + (char)0xD800 + "b";

        Assert.Equal([new TextWord(0, 1), new TextWord(1, 2), new TextWord(2, 3)], WordScanner.Scan(text));
        Assert.Equal("a\uFFFDb", PlainText.Read(text, TestContext.Current.CancellationToken).Text);
    }

    [Fact]
    public void Places_lead_back_to_the_text_as_it_was_given()
    {
        // A soft hyphen in a word, an accent of its own behind a letter, and a byte order mark at the beginning.
        const string original = "\uFEFFсло\u00ADво и\u0306од \U0001F600";
        PlainText plain = PlainText.Read(original, TestContext.Current.CancellationToken);

        Assert.Equal("слово йод \U0001F600", plain.Text);
        Assert.Equal((1, 6), plain.Find(0, 5));
        Assert.Equal((8, 4), plain.Find(6, 3));
        Assert.Equal((8, 2), plain.Find(6, 1));
        Assert.Equal((13, 2), plain.Find(10, 2));
        Assert.Equal((5, 0), plain.Find(3, 0));
        Assert.Equal((original.Length, 0), plain.Find(plain.Text.Length, 0));
    }

    [Theory]
    [InlineData("\u062B\u0645\u0651\u064E")]
    [InlineData("\u0315\u0301\u0316")]
    public void A_word_whose_marks_change_their_order_keeps_its_place(string word)
    {
        PlainText plain = PlainText.Read($"a {word} b", TestContext.Current.CancellationToken);

        Assert.NotEqual(word, plain.Text[2..^2]);
        Assert.Equal((2, word.Length), plain.Find(2, plain.Text.Length - 4));
    }
}
