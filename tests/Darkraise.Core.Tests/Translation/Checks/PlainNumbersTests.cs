using Darkraise.Translation;

namespace Darkraise.Tests.Translation.Checks;

public sealed class PlainNumbersTests
{
    [Theory]
    [InlineData("Ещё 59 дней", "59 days more", "")]
    [InlineData("Ещё 59 дней", "39 days more", "59")]
    [InlineData("С 1 до 10 000", "From 1 to 1,000", "1|10 000")]
    [InlineData("10 000 и 007", "7 and 10,000", "")]
    [InlineData("7 и 7", "7", "7|7")]
    [InlineData("5-й день, T34, 3D", "The fifth day", "")]
    [InlineData("5-й день из 9", "The fifth day", "9")]
    public void All_numbers_are_found_when_one_is_missing(string text, string translation, string expected) =>
        Assert.Equal(
            expected,
            string.Join(
                '|',
                PlainNumbers.FindUnlessKept(text, translation).Select(place => text.Substring(place.Start, place.Length))
            )
        );
}
