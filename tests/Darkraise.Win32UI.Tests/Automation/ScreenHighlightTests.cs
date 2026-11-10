using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation;

public sealed class ScreenHighlightTests
{
    [Theory]
    [InlineData(1.0, 10, 20, 30, 40, 7, 17, 36, 46)]
    [InlineData(2.0, 10, 20, 30, 40, 4, 14, 42, 52)]
    public void FrameRect_GrowsByTheScaledBorderOnEverySide(
        double scale,
        int x,
        int y,
        int width,
        int height,
        int fx,
        int fy,
        int fw,
        int fh
    )
    {
        var frame = ScreenHighlight.FrameRect(AutoRect.FromXYWH(x, y, width, height), scale);

        Assert.Equal(AutoRect.FromXYWH(fx, fy, fw, fh), frame);
    }
}
