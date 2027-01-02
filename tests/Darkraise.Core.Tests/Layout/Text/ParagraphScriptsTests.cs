using Darkraise.Layout;
using Darkraise.Layout.Text;

namespace Darkraise.Tests.Layout.Text;

/// <summary>The script that brackets, digits and signs at a run's beginning have in their paragraph.</summary>
[Trait("Category", "Webview")]
public sealed class ParagraphScriptsTests
{
    private const char Dal = '\u062F';

    // The text has the run between two bars.
    private static TextRunContext? Of(string text, bool isRightToLeft = true)
    {
        string[] parts = text.Split('|');
        return new JoiningText(string.Concat(parts), []).ContextOf(parts[0].Length, parts[1].Length, isRightToLeft);
    }

    [Theory]
    [InlineData("r| (\u062F)|", "r")]
    [InlineData("r (\u062F|)|", "r")]
    [InlineData("\u062F (r|)|", "\u062F")]
    [InlineData("12 r \u05D0| - \u062F|", "\u05D0")]
    [InlineData("|(|r)", "r")]
    public void A_sign_is_set_in_the_script_of_its_paragraph(string text, string letter) =>
        Assert.Equal(letter, Of(text)!.Before);

    [Theory]
    [InlineData("r| |\u062F")]
    [InlineData("r| \u062F|")]
    [InlineData("\u062F |(\u062F)|")]
    [InlineData("\u062F| - \u062F|")]
    [InlineData("12| - |12")]
    [InlineData("r|\u0301\u05D0|")]
    public void A_run_that_says_it_alone_gets_no_letter(string text) => Assert.Equal("", Of(text)!.Before);

    [Fact]
    public void Digits_from_left_to_right_get_the_letter_too() =>
        Assert.Equal(
            (false, $"{Dal}"),
            (Of($"{Dal} |12|", isRightToLeft: false)!.IsRightToLeft, Of($"{Dal} |12|", false)!.Before)
        );

    [Fact]
    public void Letters_that_join_the_run_come_first() => Assert.Equal("r(\u0628", Of("r(\u0628|\u0640(|")!.Before);
}
