namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// The Direct2D checkerboard: one fill through a cached, wrapping bitmap brush, rendered through a real software
/// target, so a wrong texel order, transform or premultiplication shows as different pixels.
/// </summary>
public class D2DCheckerboardTests
{
    private static readonly Color Base = new(0x20, 0x40, 0x60);
    private static readonly Color Alternate = new(0xC0, 0x80, 0x40);

    [Theory]
    [InlineData(96f, 2f)]
    [InlineData(144f, 0f)]
    public void TheBrushFill_PaintsEveryDevicePixelAsThePerSquareFillWould(float dpi, float originPx)
    {
        float scale = dpi / 96f;
        int brushes = -1;
        var surface = D2DOffscreenHarness.Render(
            16,
            ctx =>
            {
                ctx.FillCheckerboard(0, 0, 16 / scale, 16 / scale, originPx / scale, 0, 4 / scale, Base, Alternate);
                ctx.FillCheckerboard(0, 0, 16 / scale, 16 / scale, originPx / scale, 0, 4 / scale, Base, Alternate);
                brushes = ctx.CheckerboardBrushCountForTest;
            },
            dpi: dpi
        );

        Assert.Equal(1, brushes);
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                int column = (int)Math.Floor((x - originPx) / 4.0);
                int row = y / 4;
                var expected = ((row + column) & 1) == 0 ? Alternate : Base;
                Assert.Equal((expected.B, expected.G, expected.R, (byte)255), surface.At(x, y));
            }
        }
    }

    [Fact]
    public void TwoColourPairs_GetABrushEach()
    {
        int brushes = -1;
        D2DOffscreenHarness.Render(
            8,
            ctx =>
            {
                ctx.FillCheckerboard(0, 0, 8, 8, 0, 0, 4, Base, Alternate);
                ctx.FillCheckerboard(0, 0, 8, 8, 0, 0, 4, Alternate, Base);
                brushes = ctx.CheckerboardBrushCountForTest;
            }
        );

        Assert.Equal(2, brushes);
    }
}
