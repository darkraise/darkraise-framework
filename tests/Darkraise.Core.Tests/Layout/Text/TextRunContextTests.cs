using Darkraise.Layout.Text;

namespace Darkraise.Tests.Layout.Text;

/// <summary>Which characters around a run its letters may join.</summary>
[Trait("Category", "Webview")]
public sealed class TextRunContextTests
{
    // Beh joins on both sides, alef only what is before it; fatha is a mark.
    private const char Beh = '\u0628';
    private const char Alef = '\u0627';
    private const char Fatha = '\u064E';

    // The text has the run between two bars.
    private static TextRunContext? Of(string text, bool isRightToLeft = true)
    {
        string[] parts = text.Split('|');
        return TextRunContext.Of(string.Concat(parts), parts[0].Length, parts[1].Length, isRightToLeft);
    }

    [Theory]
    [InlineData("one |two| three")]
    [InlineData("a|b|c")]
    [InlineData("\u0628 |x| \u0628")]
    [InlineData("|x|")]
    [InlineData("\u0301|\u0301|\u0301")]
    [InlineData("a\u0301|\u0301|b")]
    public void A_run_from_left_to_right_that_joins_nothing_has_none(string text) => Assert.Null(Of(text, isRightToLeft: false));

    // As bdo sets it: without a context its letters would turn round again.
    [Theory]
    [InlineData("a|\u05D0\u05D1|b")]
    [InlineData("|a \u0628|")]
    public void A_run_from_left_to_right_with_letters_of_the_other_way_has_one(string text) =>
        Assert.Equal(
            (false, "", ""),
            (Of(text, isRightToLeft: false)!.IsRightToLeft, Of(text, false)!.Before, Of(text, false)!.After)
        );

    [Fact]
    public void Letters_that_join_across_the_border_are_kept()
    {
        TextRunContext context = Of($"{Beh}{Beh}|{Beh}{Beh}|{Alef}{Beh}", isRightToLeft: false)!;

        Assert.Equal((false, $"{Beh}{Beh}", $"{Alef}{Beh}"), (context.IsRightToLeft, context.Before, context.After));
    }

    [Fact]
    public void Marks_do_not_part_letters_and_a_space_does()
    {
        TextRunContext context = Of($"{Beh}{Fatha}|{Fatha}{Beh}| {Beh}")!;

        Assert.Equal(($"{Beh}{Fatha}", ""), (context.Before, context.After));
        Assert.Equal(
            (true, "", ""),
            (Of($"{Beh}\u200C|{Beh}|")!.IsRightToLeft, Of($"{Beh}\u200C|{Beh}|")!.Before, context.After)
        );
    }

    [Fact]
    public void Marks_alone_go_with_the_letter_they_stand_on()
    {
        TextRunContext context = Of($"{Beh}|{Fatha}|{Beh}", isRightToLeft: false)!;

        Assert.Equal((Beh.ToString(), Beh.ToString()), (context.Before, context.After));
    }

    [Fact]
    public void Only_the_nearest_five_characters_are_kept()
    {
        // Adlam's letters are pairs of units.
        string adlam = string.Concat(Enumerable.Repeat("\U0001E900", 9));
        TextRunContext context = Of($"{new string(Beh, 20)}|{Beh}\U0001E900|{adlam}")!;

        Assert.Equal(new string(Beh, 5), context.Before);
        Assert.Equal(10, context.After.Length);
    }

    [Fact]
    public void Halves_of_pairs_are_no_letters() => Assert.Equal("", Of("\uDC00|\uD83A|\uDC00x")!.Before);

    [Fact]
    public void Equal_contexts_are_equal() => Assert.Equal(Of($"{Beh}|{Beh}|"), Of($"{Beh}|{Beh}|"));
}
