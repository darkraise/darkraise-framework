using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Tests.Win32UI;

public class RenderTargetPresentOptionTests
{
    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("TRUE", false)]
    public void PresentOptionFollowsTheEnvironmentValue(string? value, bool immediately)
    {
        var expected = immediately ? D2D1_PRESENT_OPTIONS.Immediately : D2D1_PRESENT_OPTIONS.None;

        Assert.Equal(expected, D2DRenderTargetManager.PresentOptionsFor(value));
    }
}
