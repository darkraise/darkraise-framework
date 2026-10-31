namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Text;

public class NameFitTests
{
    private static float Chars(string text) => text.Length;

    // The wide letter costs three and everything else one, so a cut that counted characters instead of asking
    // the callback would come out different.
    private static float WideW(string text) => text.Sum(c => c == 'W' ? 3f : 1f);

    [Theory]
    [InlineData("hat.tex", 7, "hat.tex")]
    [InlineData("hat.tex", 20, "hat.tex")]
    [InlineData("inventoryimages1_long_name.tex", 14, "invento…me.tex")]
    [InlineData("abcdefghijkl.xml", 10, "abcde….xml")]
    [InlineData("abcdefghijkl.xml", 8, "abc….xml")]
    [InlineData("abcdefghijkl.xml", 5, "….xml")]
    [InlineData("abcdefghij", 7, "abc…hij")]
    [InlineData(".hidden_file_name", 8, ".hid…ame")]
    [InlineData("abcdef.txt", 3, "a…t")]
    [InlineData("abcdef.txt", 2, "a…")]
    [InlineData("abcdef.txt", 1, "…")]
    public void CutsTheMiddleAndKeepsTheEndOfTheName(string name, float room, string expected) =>
        Assert.Equal(expected, NameFit.CutMiddle(name, room, Chars));

    [Fact]
    public void TwoNamesThatDifferOnlyInTheirExtensionStayDistinct()
    {
        Assert.Equal("x_lo….tex", NameFit.CutMiddle("x_long_stem_name.tex", 9, Chars));
        Assert.Equal("x_lo….xml", NameFit.CutMiddle("x_long_stem_name.xml", 9, Chars));
    }

    [Fact]
    public void TheResultNeverExceedsTheRoomOnceTwoCharactersFit()
    {
        const string name = "inventoryimages1_long_name.tex";
        for (int room = 2; room < name.Length; room++)
        {
            string cut = NameFit.CutMiddle(name, room, Chars);
            Assert.True(cut.Length <= room, $"room {room}: '{cut}'");
            Assert.Contains('…', cut);
        }
    }

    [Fact]
    public void ItMeasuresWithTheCallbackItIsGiven() => Assert.Equal("WW….png", NameFit.CutMiddle("WWWWWWWWWW.png", 12, WideW));
}
