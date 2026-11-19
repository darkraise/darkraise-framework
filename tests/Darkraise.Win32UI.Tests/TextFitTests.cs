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
    public void CutEnd_KeepsTheWholeTextOrAtLeastTheFloor(string text, float room, int keep, string expected) =>
        Assert.Equal(expected, TextFit.CutEnd(text, room, Measure, keep));
}
