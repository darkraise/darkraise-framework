namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Text;

public class TextFitTests
{
    static float Measure(string text) => text.Length * 7f;

    [Theory]
    [InlineData("Quarterly", 100f, 8, "Quarterly")]
    [InlineData("Quarterly invoice export", 70f, 8, "Quarterly…")]
    [InlineData("Quarterly invoice export", 20f, 8, "Quarterl…")]
    [InlineData("Last fired", 35f, 4, "Last…")]
    [InlineData("Last fired", 10f, 4, "Last…")]
    [InlineData("Flow", 10f, 4, "Flow")]
    [InlineData("a   bcdef", 30f, 3, "a  …")]
    [InlineData("ab   cdefgh", 30f, 3, "ab …")]
    public void CutEnd_KeepsTheWholeTextOrAtLeastTheFloor(string text, float room, int keep, string expected) =>
        Assert.Equal(expected, TextFit.CutEnd(text, room, Measure, keep));

    // A1: a cut never splits a surrogate pair. "ab😀cdefgh" is a, b, a high and a low surrogate, then c to h.
    [Theory]
    [InlineData(28f, 2, "ab…")] // the longest fitting prefix, "ab" + high surrogate, would split the pair
    [InlineData(10f, 3, "ab😀…")] // the floor fallback text[..3] would split it
    public void CutEnd_NeverSplitsASurrogatePair(float room, int keep, string expected)
    {
        var cut = TextFit.CutEnd("ab😀cdefgh", room, Measure, keep);

        Assert.Equal(expected, cut);
    }
}
