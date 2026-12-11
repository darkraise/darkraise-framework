using Darkraise.Assets;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Tests.Assets;

public sealed class AssetPreviewTests
{
    // Each pixel's blue byte is its x, green its y, red 0, alpha 255.
    private static PixelBuffer Ramp(int width, int height)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(width, height, AssetPreview.Format);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row[x * 4] = (byte)x;
                row[(x * 4) + 1] = (byte)y;
                row[(x * 4) + 3] = 255;
            }
        }

        return buffer;
    }

    private static (byte B, byte G) At(PixelBuffer buffer, int x, int y)
    {
        ReadOnlySpan<byte> row = buffer.GetRow(0, y);
        return (row[x * 4], row[(x * 4) + 1]);
    }

    [Fact]
    public void A_region_smaller_than_the_limit_is_copied_pixel_for_pixel()
    {
        using PixelBuffer sheet = Ramp(16, 8);

        using PixelBuffer part = AssetPreview.Scale(sheet, new RectI(4, 2, 3, 5), 32);

        Assert.Equal((3, 5), (part.Width, part.Height));
        Assert.Equal((4, 2), At(part, 0, 0));
        Assert.Equal((6, 6), At(part, 2, 4));
    }

    [Fact]
    public void A_larger_region_is_averaged_down_to_fit_the_limit_on_its_longer_side()
    {
        using PixelBuffer sheet = Ramp(16, 8);

        using PixelBuffer part = AssetPreview.Scale(sheet, new RectI(8, 0, 8, 4), 4);

        Assert.Equal((4, 2), (part.Width, part.Height));
        // The first output pixel averages x 8..9 and y 0..1.
        Assert.Equal((9, 1), At(part, 0, 0));
        Assert.Equal((15, 3), At(part, 3, 1));
    }

    [Fact]
    public void A_region_outside_the_source_is_refused()
    {
        using PixelBuffer sheet = Ramp(16, 8);

        Assert.Throws<ArgumentOutOfRangeException>(() => AssetPreview.Scale(sheet, new RectI(10, 0, 8, 4), 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => AssetPreview.Scale(sheet, new RectI(0, 0, 0, 4), 4));
    }
}
