using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class PictureSheetTests
{
    [Fact]
    public void Place_GoesRowByRow_InTheirOrder_AndCountsOnOverTheSheets()
    {
        IReadOnlyList<PictureSheet> sheets = PictureSheet.Place(Enumerable.Repeat(new SizeI(512, 512), 11).ToArray());

        Assert.Equal([1, 10], sheets.Select(sheet => sheet.First));
        Assert.Equal(
            [new RectI(0, 0, 512, 512), new RectI(516, 0, 512, 512), new RectI(1032, 0, 512, 512), new RectI(0, 516, 512, 512)],
            sheets[0].Cells.Take(4)
        );
        Assert.Equal((9, 1544, 1544), (sheets[0].Cells.Count, sheets[0].Width, sheets[0].Height));
        Assert.Equal((2, 1028, 512), (sheets[1].Cells.Count, sheets[1].Width, sheets[1].Height));
    }

    [Fact]
    public void Place_PicturesOfDifferentSizes_ARowIsAsHighAsItsHighest()
    {
        PictureSheet sheet = Assert.Single(PictureSheet.Place([new(900, 100), new(300, 400), new(900, 50), new(20, 1400)]));

        Assert.Equal(
            [new RectI(0, 0, 900, 100), new RectI(904, 0, 300, 400), new RectI(0, 404, 900, 50), new RectI(904, 404, 20, 1400)],
            sheet.Cells
        );
        Assert.Equal((1204, 1804), (sheet.Width, sheet.Height));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1900, 1900)]
    public void Place_OneAlone_IsAsLargeAsThePicture(int width, int height)
    {
        PictureSheet sheet = Assert.Single(PictureSheet.Place([new(width, height)]));

        Assert.Equal((width, height), (sheet.Width, sheet.Height));
        // Nothing fits beside or below the largest.
        Assert.Equal(width == 1 ? 1 : 2, PictureSheet.Place([new(width, height), new(1, 1)]).Count);
    }

    [Theory]
    [InlineData(1901, 10)]
    [InlineData(10, 1901)]
    [InlineData(0, 10)]
    public void Place_WhatNoSheetTakes_IsRefused(int width, int height)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => PictureSheet.Place([new(9, 9), new(width, height)]));

        Assert.Contains($"picture 2 has {width} by {height}", error.Message, StringComparison.Ordinal);
        Assert.Empty(PictureSheet.Place([]));
    }

    [Fact]
    public void Show_TakesThemInAnyOrder_EachInItsPlaceWithItsNumber()
    {
        using PictureSheet sheet = PictureSheet.Place([new(200, 200), new(40, 40)])[0];
        using PixelBuffer red = Plain(200, 200, PixelFormat.Bgra8, 0, 0, 200, 255);
        using PixelBuffer blue = Plain(40, 40, PixelFormat.Rgba8, 0, 0, 200, 255);

        sheet.Show(2, blue);
        Assert.False(sheet.IsFull);
        sheet.Show(1, red);

        Assert.True(sheet.IsFull);
        Assert.Equal((200, 0, 0), At(sheet, 199, 199));
        Assert.Equal((0, 0, 200), At(sheet, 204 + 39, 39));
        // Between them and below the smaller one it is white.
        Assert.Equal((255, 255, 255), At(sheet, 201, 100));
        Assert.Equal((255, 255, 255), At(sheet, 210, 100));
        // A 1 of three dots each on white, in the corner alone: its foot is black from side to side.
        Assert.Equal((255, 255, 255), At(sheet, 0, 0));
        Assert.All(Enumerable.Range(6, 9), x => Assert.Equal((0, 0, 0), At(sheet, x, 6 + 14)));
        Assert.Equal((255, 255, 255), At(sheet, 6, 6));
        Assert.Equal((200, 0, 0), At(sheet, 21, 0));
        Assert.Equal((200, 0, 0), At(sheet, 0, 27));
        // The small picture has a small number.
        Assert.Equal((0, 0, 0), At(sheet, 204 + 2, 2));
        Assert.Equal((0, 0, 200), At(sheet, 204 + 7, 0));
    }

    [Fact]
    public void Show_WhatIsClear_IsWhite()
    {
        using PictureSheet sheet = PictureSheet.Place([new(40, 40)])[0];
        using PixelBuffer half = Plain(40, 40, PixelFormat.Rgba8, 0, 100, 200, 0);
        half.GetRow(0, 30)[(30 * 4) + 3] = 51;

        sheet.Show(1, half);

        Assert.Equal((255, 255, 255), At(sheet, 20, 20));
        Assert.Equal((204, 224, 244), At(sheet, 30, 30));
    }

    [Fact]
    public void Show_AnotherSizeFormatOrNumber_IsRefused()
    {
        using PictureSheet sheet = PictureSheet.Place(Enumerable.Repeat(new SizeI(1900, 1900), 2).ToArray())[1];
        using PixelBuffer small = Plain(8, 8, PixelFormat.Rgba8, 0, 0, 0, 255);
        using PixelBuffer grey = PixelBuffer.Allocate(1900, 1900, PixelFormat.Gray8);

        Assert.Throws<ArgumentException>(() => sheet.Show(2, small));
        Assert.Throws<ArgumentException>(() => sheet.Show(2, grey));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.Show(1, small));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.Show(3, small));
        Assert.False(sheet.IsFull);
    }

    private static PixelBuffer Plain(int width, int height, PixelFormat format, params ReadOnlySpan<byte> pixel)
    {
        PixelBuffer picture = PixelBuffer.Allocate(width, height, format);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            pixel.CopyTo(picture.GetRow(0, y)[(x * 4)..]);
        return picture;
    }

    private static (int, int, int) At(PictureSheet sheet, int x, int y)
    {
        ReadOnlySpan<byte> pixel = sheet.Picture.GetRow(0, y).Slice(x * 4, 4);
        Assert.Equal(255, pixel[3]);
        return (pixel[0], pixel[1], pixel[2]);
    }
}
