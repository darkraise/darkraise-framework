using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// Rule P1, which BidiTest.txt leaves to an implementation's own tests: a paragraph ends just after each paragraph
/// separator, a CR LF ending after its LF.
/// </summary>
public sealed class BidiSplitTests
{
    [Theory]
    [InlineData("a\r\nb", new[] { 0, 3, 3, 1 })]
    [InlineData("a\rb", new[] { 0, 2, 2, 1 })]
    [InlineData("a\nb", new[] { 0, 2, 2, 1 })]
    [InlineData("a\u0085b", new[] { 0, 2, 2, 1 })]
    [InlineData("a\u2029b", new[] { 0, 2, 2, 1 })]
    [InlineData("a\u001Cb\u001Dc\u001Ed", new[] { 0, 2, 2, 2, 4, 2, 6, 1 })]
    [InlineData("\r\r\n\n", new[] { 0, 1, 1, 2, 3, 1 })]
    [InlineData("abc\n", new[] { 0, 4 })]
    [InlineData("abc", new[] { 0, 3 })]
    [InlineData("\u2028a\u000Bb\tc", new[] { 0, 6 })]
    [InlineData("", new int[0])]
    public void Paragraphs_end_after_each_separator(string text, int[] expected)
    {
        var ranges = new List<int>();
        foreach (TextRange paragraph in BidiParagraph.Split(text))
        {
            ranges.Add(paragraph.Start);
            ranges.Add(paragraph.Length);
        }
        Assert.Equal(expected, ranges);
    }

    [Fact]
    public void Exactly_the_Bidi_Class_B_characters_separate_paragraphs()
    {
        string[] classes = UcdFiles.Enumerated("extracted/DerivedBidiClass.txt", UcdFiles.Aliases("bc"));
        var separators = new List<int>();
        for (int c = 0; c <= 0xFFFF; c++)
        {
            int count = 0;
            foreach (TextRange _ in BidiParagraph.Split($"a{(char)c}b"))
                count++;
            bool expected = classes[c] == "B";
            Assert.True(count == (expected ? 2 : 1), $"U+{c:X4} gives {count} paragraphs");
            if (expected)
                separators.Add(c);
        }
        Assert.Equal([0x000A, 0x000D, 0x001C, 0x001D, 0x001E, 0x0085, 0x2029], separators);
        for (int c = 0x10000; c < UcdFiles.CodePoints; c++)
            Assert.True(classes[c] != "B", $"U+{c:X} is a paragraph separator outside the BMP");
    }

    [Fact]
    public void Each_paragraph_takes_its_own_level()
    {
        const string text = "abc\u2029\u05D0\u05D1 de\nfg";
        var levels = new List<byte>();
        foreach (TextRange range in BidiParagraph.Split(text))
            levels.Add(BidiParagraph.Create(text.AsSpan(range.Start, range.Length), BidiDirection.Auto).ParagraphLevel);
        Assert.Equal([0, 1, 0], levels);
    }
}
