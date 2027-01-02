using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// What neither Unicode file covers: supplementary-plane text and surrogate pairs (BidiCharacterTest.txt 16.0.0 holds
/// nothing above U+FFFF), lone surrogates, and rules L1-L2 over several lines (BidiTest.txt takes each case as one
/// line). Each expectation is worked out by hand from the rules named beside it.
/// </summary>
public sealed class BidiHandWrittenTests
{
    private const string Alef = "\u05D0";
    private const string Bet = "\u05D1";
    private const string Gimel = "\u05D2";
    private const string Dalet = "\u05D3";
    private const string AdlamAlif = "\U0001E900"; // Bidi_Class R
    private const string AdlamDaali = "\U0001E901"; // Bidi_Class R
    private const string HanifiA = "\U00010D00"; // Bidi_Class AL

    [Fact]
    public void Supplementary_right_to_left_letters_resolve_as_one_character_each()
    {
        // a b sp [Alif] [Daali] sp c d, paragraph level 0 (P2: a). N1: each space sits between L and R, so takes the
        // embedding direction, L. I1: the Adlam letters (R at level 0) go to 1, both units of each pair.
        string text = "ab " + AdlamAlif + AdlamDaali + " cd";
        BidiParagraph paragraph = BidiParagraph.Create(text, BidiDirection.Auto);
        Assert.Equal(0, paragraph.ParagraphLevel);
        Assert.Equal([0, 0, 0, 1, 1, 1, 1, 0, 0, 0], paragraph.Levels.ToArray());
        Assert.Equal([new(0, 3, 0), new(3, 4, 1), new(7, 3, 0)], paragraph.GetVisualRuns(0, text.Length));
    }

    [Fact]
    public void A_supplementary_strong_character_sets_the_paragraph_level()
    {
        // P2-P3: the first strong character is Alif (R), so the level is 1; read as two surrogate code units (class L)
        // it would be 0. N1: the space between R and L takes the embedding direction, R (level 1); I2: a and b (L at
        // an odd level) go to 2. L2 reverses the line at level 1: "ab" comes first, then the space and Alif.
        string text = AdlamAlif + " ab";
        BidiParagraph paragraph = BidiParagraph.Create(text, BidiDirection.Auto);
        Assert.Equal(1, paragraph.ParagraphLevel);
        Assert.Equal([1, 1, 1, 2, 2], paragraph.Levels.ToArray());
        Assert.Equal([new(3, 2, 2), new(0, 3, 1)], paragraph.GetVisualRuns(0, text.Length));
    }

    [Fact]
    public void Digits_after_a_supplementary_arabic_letter_become_arabic_numbers()
    {
        // W2: EN after AL (Hanifi Rohingya A) becomes AN; W3: AL becomes R. N1: the space between R and AN (counted
        // as R) is R. I1 at level 0: R goes to 1, AN to 2. L2: the digits reverse at 2, then the whole line at 1,
        // so the digits show first, left to right, then the space and the letter. A right-to-left run's code units
        // are in reverse order here; a renderer reverses by code point and keeps each surrogate pair in order.
        string text = HanifiA + " 12";
        BidiParagraph paragraph = BidiParagraph.Create(text, BidiDirection.LeftToRight);
        Assert.Equal([1, 1, 1, 2, 2], paragraph.Levels.ToArray());
        Assert.Equal([new(3, 2, 2), new(0, 3, 1)], paragraph.GetVisualRuns(0, text.Length));
        Assert.Equal([3, 4, 2, 1, 0], BidiConformanceTests.Display(paragraph, 0, text.Length).Order);
    }

    [Fact]
    public void A_lone_surrogate_is_a_left_to_right_character()
    {
        // A lone surrogate has the class of an unassigned surrogate code point, L. Between two R letters in a level 1
        // paragraph (P2: Alef), I2 takes it to 2; L2 reverses the line at 1.
        string text = Alef + "\uDC00" + Bet;
        BidiParagraph paragraph = BidiParagraph.Create(text, BidiDirection.Auto);
        Assert.Equal(1, paragraph.ParagraphLevel);
        Assert.Equal([1, 2, 1], paragraph.Levels.ToArray());
        Assert.Equal([new(2, 1, 1), new(1, 1, 2), new(0, 1, 1)], paragraph.GetVisualRuns(0, text.Length));

        // A high surrogate at the end, one before a letter, and a low one before a high one: each unit alone, L.
        Assert.Equal([1, 2], BidiParagraph.Create(Alef + "\uD83A", BidiDirection.Auto).Levels.ToArray());
        Assert.Equal([0, 0], BidiParagraph.Create("\uD83Aa", BidiDirection.Auto).Levels.ToArray());
        BidiParagraph reversedPair = BidiParagraph.Create("\uDC00\uD83A", BidiDirection.RightToLeft);
        Assert.Equal([2, 2], reversedPair.Levels.ToArray());
    }

    [Fact]
    public void Each_line_resets_its_trailing_white_space_and_reorders_alone()
    {
        // Alef Bet sp c d sp e f sp Gimel Dalet in a level 1 paragraph. I2: c d e f go to 2. N1: the space between d
        // and e is between L and L, so L (2); the others sit between R and L and take the embedding direction, R (1).
        string text = Alef + Bet + " cd ef " + Gimel + Dalet;
        BidiParagraph paragraph = BidiParagraph.Create(text, BidiDirection.RightToLeft);
        Assert.Equal([1, 1, 1, 2, 2, 2, 2, 2, 1, 1, 1], paragraph.Levels.ToArray());

        // Line 1 is "Alef Bet sp c d sp": L1 resets the trailing space to 1. L2 reverses "cd" at 2, then the line at 1:
        // sp, c d, sp Bet Alef.
        (int[] levels, List<int> order) = BidiConformanceTests.Display(paragraph, 0, 6);
        Assert.Equal([1, 1, 1, 2, 2, 1], levels);
        Assert.Equal([new(5, 1, 1), new(3, 2, 2), new(0, 3, 1)], paragraph.GetVisualRuns(0, 6));
        Assert.Equal([5, 3, 4, 2, 1, 0], order);

        // Line 2 is "e f sp Gimel Dalet", reordered by itself: Dalet Gimel sp, then e f.
        Assert.Equal([new(8, 3, 1), new(6, 2, 2)], paragraph.GetVisualRuns(6, 5));
        Assert.Equal([10, 9, 8, 6, 7], BidiConformanceTests.Display(paragraph, 6, 5).Order);

        // As one line, the space between d and e keeps level 2 and joins "cd ef".
        Assert.Equal([new(8, 3, 1), new(3, 5, 2), new(0, 3, 1)], paragraph.GetVisualRuns(0, text.Length));
    }

    [Fact]
    public void Trailing_white_space_includes_characters_X9_removed()
    {
        // a b sp ZWSP sp c d in a level 1 paragraph: I2 takes the letters to 2; N1 resolves the two spaces (adjacent
        // once X9 removes the ZWSP, class BN) between L and L to L, so 2; the ZWSP takes the level before it, 2.
        // Line 1 ends "sp ZWSP": L1 resets both to 1 (section 5.2 counts BN with the white space). Line 2 starts with
        // a space, which is not trailing and keeps 2.
        string text = "ab \u200B cd";
        BidiParagraph paragraph = BidiParagraph.Create(text, BidiDirection.RightToLeft);
        Assert.Equal([2, 2, 2, 2, 2, 2, 2], paragraph.Levels.ToArray());
        Assert.Equal([new(2, 2, 1), new(0, 2, 2)], paragraph.GetVisualRuns(0, 4));
        Assert.Equal([3, 2, 0, 1], BidiConformanceTests.Display(paragraph, 0, 4).Order);
        Assert.Equal([new(4, 3, 2)], paragraph.GetVisualRuns(4, 3));
    }

    [Fact]
    public void A_segment_separator_and_the_isolates_before_it_return_to_the_paragraph_level()
    {
        // Level 0: Alef Bet tab Gimel Dalet. N1 resolves the tab (between R and R) to R, level 1 in Levels; L1 resets
        // it to 0 on any line, so each pair of letters reverses alone.
        string hebrew = Alef + Bet + "\t" + Gimel + Dalet;
        BidiParagraph paragraph = BidiParagraph.Create(hebrew, BidiDirection.LeftToRight);
        Assert.Equal([1, 1, 1, 1, 1], paragraph.Levels.ToArray());
        Assert.Equal([new(0, 2, 1), new(2, 1, 0), new(3, 2, 1)], paragraph.GetVisualRuns(0, hebrew.Length));
        Assert.Equal([1, 0, 2, 4, 3], BidiConformanceTests.Display(paragraph, 0, hebrew.Length).Order);

        // Level 1: a LRI b PDI sp tab c. X5a: LRI takes level 1 and b level 2; X6a: PDI returns to 1. N1: LRI, PDI, sp
        // and tab lie between a and c (both L) in one isolating run sequence, so L, level 2. L1 resets the tab and the
        // PDI and space before it to 1; b, a letter, ends that sequence, so the LRI keeps 2.
        string isolated = "a\u2066b\u2069 \tc";
        paragraph = BidiParagraph.Create(isolated, BidiDirection.RightToLeft);
        Assert.Equal([2, 2, 2, 2, 2, 2, 2], paragraph.Levels.ToArray());
        (int[] levels, List<int> order) = BidiConformanceTests.Display(paragraph, 0, isolated.Length);
        Assert.Equal([2, 2, 2, 1, 1, 1, 2], levels);
        Assert.Equal([6, 5, 4, 3, 0, 1, 2], order);
    }

    [Fact]
    public void The_paragraph_level_skips_isolated_text()
    {
        // P2: the characters between an isolate initiator and its matching PDI are skipped, and those after an
        // initiator without one, to the paragraph's end.
        Assert.Equal(1, BidiParagraph.Create("\u2066abc\u2069" + Alef, BidiDirection.Auto).ParagraphLevel);
        Assert.Equal(0, BidiParagraph.Create("\u2066abc" + Alef, BidiDirection.Auto).ParagraphLevel);
        Assert.Equal(0, BidiParagraph.Create("123", BidiDirection.Auto).ParagraphLevel);
        Assert.Equal(1, BidiParagraph.Create("abc", BidiDirection.RightToLeft).ParagraphLevel);
    }

    [Fact]
    public void Empty_text_and_empty_lines_have_no_runs()
    {
        BidiParagraph paragraph = BidiParagraph.Create("", BidiDirection.Auto);
        Assert.Equal(0, paragraph.Length);
        Assert.Empty(paragraph.GetVisualRuns(0, 0));
        Assert.Empty(BidiParagraph.Create("abc", BidiDirection.Auto).GetVisualRuns(3, 0));
    }

    [Fact]
    public void Arguments_outside_their_ranges_are_refused()
    {
        BidiParagraph paragraph = BidiParagraph.Create("abc", BidiDirection.Auto);
        Assert.Throws<ArgumentOutOfRangeException>(() => paragraph.GetVisualRuns(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => paragraph.GetVisualRuns(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => paragraph.GetVisualRuns(4, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => paragraph.GetVisualRuns(1, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => BidiParagraph.Create("abc", (BidiDirection)3));
    }

    [Fact]
    public void A_cancelled_token_stops_resolution()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => BidiParagraph.Create("abc", BidiDirection.Auto, source.Token));
        string longText = new('a', 100_000);
        Assert.Throws<OperationCanceledException>(() => BidiParagraph.Create(longText, BidiDirection.Auto, source.Token));
    }

    [Fact]
    public void A_separator_before_the_end_of_an_isolate_parts_the_sequence()
    {
        // LRI at level 0, b at 2, then a separator, PDI and a letter at 0. BD13 joins two level runs only when the second
        // begins with the matching PDI, and it begins with the separator. X10: the first sequence ends at the paragraph
        // level, so LRI lies between R and L and takes the embedding direction (N2); PDI follows the L of level 2.
        string text = Alef + "\u2066b\u2029\u2069" + Bet;
        BidiParagraph paragraph = BidiParagraph.Create(text, BidiDirection.LeftToRight);
        Assert.Equal([1, 0, 2, 0, 0, 1], paragraph.Levels.ToArray());
    }

    [Fact]
    public void Mirrored_characters_name_their_mirrors()
    {
        Assert.True(BidiParagraph.TryGetMirror('(', out int mirror));
        Assert.Equal(')', mirror);
        Assert.True(BidiParagraph.TryGetMirror(0x2264, out mirror));
        Assert.Equal(0x2265, mirror);
        Assert.False(BidiParagraph.TryGetMirror('a', out mirror));
        Assert.Equal(0, mirror);
        Assert.True(new BidiRun(0, 1, 3).IsRightToLeft);
        Assert.False(new BidiRun(0, 1, 2).IsRightToLeft);
    }
}
