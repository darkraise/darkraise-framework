namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;

public class BackdropBlurDpiTests
{
    /// <summary>
    /// The blur is composited over the backdrop at full opacity, so only a hard-edged backdrop can show a
    /// region the blur failed to cover. When a fallback pyramid level inherits the parent DPI while its
    /// rectangles stay in pixels, the blurred image lands on the top-left two thirds of the region and the
    /// outer third keeps its sharp stripes. The path that ran is asserted, so a device-context failure
    /// cannot silently turn a "gaussian" case into a second fallback case.
    /// </summary>
    [Theory]
    [InlineData(96f, false, "fallback")]
    [InlineData(144f, false, "fallback")]
    [InlineData(96f, true, "gaussian")]
    [InlineData(144f, true, "gaussian")]
    public void BackdropBlur_OverASolidBackdrop_StaysSolid(float dpi, bool createDeviceContext, string expectedPath)
    {
        const int size = 96;
        float dips = size * 96f / dpi;
        string? path = null;

        float dipsPerPixel = 96f / dpi;

        var surface = D2DOffscreenHarness.Render(
            size,
            ctx =>
            {
                // Black backdrop with 4-pixel white stripes every 8 pixels: a hard edge everywhere, so an
                // unblurred pixel reads as pure black or pure white and a blurred one as grey.
                ctx.FillRectangle(0, 0, dips, dips, new Color(0, 0, 0));
                for (int column = 0; column < size; column += 8)
                    ctx.FillRectangle(column * dipsPerPixel, 0, 4 * dipsPerPixel, dips, new Color(255, 255, 255));
                ctx.FillRoundedRectBackdropBlur(0, 0, dips, dips, new CornerRadius(0, 0, 0, 0), 8f, new Color(0, 0, 0, 0));
                path = ctx.LastBackdropBlurPathForTests;
            },
            dpi: dpi,
            createDeviceContext: createDeviceContext
        );

        Assert.Equal(expectedPath, path);
        // Column 86 sits in a black stripe (84-87) inside the region's outer third, column 10 in a white one
        // (8-11) near its left edge. Both must come out blended.
        foreach (int x in new[] { 10, 86 })
        {
            var (_, _, r, _) = surface.At(x, size / 2);
            Assert.True(r > 40 && r < 215, $"pixel ({x},{size / 2}) r={r} is not blended at dpi {dpi} via {path}");
        }
    }
}
