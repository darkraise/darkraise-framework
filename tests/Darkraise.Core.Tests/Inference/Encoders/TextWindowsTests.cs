using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Encoders;

public sealed class TextWindowsTests
{
    [Fact]
    public void A_text_that_fits_stays_whole()
    {
        Assert.Equal([new TextWindow(0, 3, 0, 6)], TextWindows.Cut(Words(2, 2, 2), 6));
        Assert.Equal([new TextWindow(0, 0, 0, 0)], TextWindows.Cut(Words(), 6));
    }

    [Fact]
    public void Parts_share_32_words_and_are_cut_between_words()
    {
        // 300 words of two tokens each, of which 128 fit.
        List<TextWindow> windows = TextWindows.Cut(Words([.. Enumerable.Repeat(2, 300)]), 257);

        Assert.Equal(
            [new TextWindow(0, 128, 0, 256), new TextWindow(96, 224, 192, 448), new TextWindow(192, 300, 384, 600)],
            windows
        );
        int[] chosen = TextWindows.Choose(windows, 300);
        // In the middle of what two parts share the first one counts.
        Assert.Equal([.. Enumerable.Repeat(0, 112), .. Enumerable.Repeat(1, 96), .. Enumerable.Repeat(2, 92)], chosen);
    }

    [Fact]
    public void Every_word_is_in_a_part_that_fits()
    {
        var random = new Random(24);
        for (int run = 0; run < 500; run++)
        {
            int most = random.Next(1, 40);
            WordTokens text = Words([.. Enumerable.Range(0, random.Next(1, 200)).Select(_ => random.Next(0, 6))]);

            List<TextWindow> windows = TextWindows.Cut(text, most);

            Assert.All(windows, window => Assert.InRange(window.EndToken - window.FirstToken, 0, most));
            int[] chosen = TextWindows.Choose(windows, text.Words.Count);
            for (int word = 0; word < chosen.Length; word++)
            {
                TextWindow window = windows[chosen[word]];
                Assert.InRange(word, window.FirstWord, window.EndWord - 1);
                if (text.HasTokens(word))
                    Assert.InRange(text.Words[word].First, window.FirstToken, window.EndToken - 1);
            }
        }
    }

    [Fact]
    public void A_word_over_the_length_of_a_part_keeps_its_beginning()
    {
        Assert.Equal(
            [new TextWindow(0, 1, 0, 2), new TextWindow(1, 2, 2, 7), new TextWindow(2, 3, 11, 12)],
            TextWindows.Cut(Words(2, 9, 1), 5)
        );
    }

    private static WordTokens Words(params int[] lengths)
    {
        List<(int, int)> words = [];
        int end = 0;
        foreach (int length in lengths)
            words.Add((end, end += length));
        return new WordTokens(new int[end], words);
    }
}
