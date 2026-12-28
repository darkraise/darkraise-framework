using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation.Ocr;

public sealed class OcrPictureTests
{
    private const uint Red = 0xFFFF0000;
    private const uint Blue = 0xFF0000FF;

    // The left half red, the right half blue.
    private static readonly ImageData Halves = new(
        [.. Enumerable.Range(0, 40 * 20).Select(i => i % 40 < 20 ? Red : Blue)],
        40,
        20
    );

    private static OcrPicture Create(AutoRect region, double scale, SizeI margin = default) =>
        OcrPicture.Create(Halves, region, scale, margin, TestContext.Current.CancellationToken);

    // Enlarged, this region is as large as the whole picture.
    [Fact]
    public void Create_ARegionEnlargedToThePicturesSize_IsStillTheRegion()
    {
        var picture = Create(new AutoRect(20, 0, 40, 10), 2);
        Assert.Equal((40, 20), (picture.Width, picture.Height));
        Assert.All(picture.Pixels, p => Assert.Equal(Blue, p));
    }

    [Fact]
    public void Create_ThePictureAsItIs_IsNotCopied() => Assert.Same(Halves.Pixels, Create(new AutoRect(0, 0, 40, 20), 1).Pixels);

    [Fact]
    public void Create_TheMargin_HasTheColourOfTheRegionsFirstPixel()
    {
        var picture = Create(new AutoRect(10, 5, 40, 20), 1, new SizeI(3, 2));
        Assert.Equal((36, 19), (picture.Width, picture.Height));
        Assert.Equal(Red, picture.Pixels[0]);
        Assert.Equal(Red, picture.Pixels[^1]);
        Assert.Equal(Blue, picture.Pixels[2 * 36 + 3 + 10]);
    }

    [Fact]
    public void ToImage_TakesMarginScaleAndPlaceBack_AndStaysInTheRegion()
    {
        var picture = Create(new AutoRect(10, 5, 40, 20), 2, new SizeI(8, 8));
        Assert.Equal(new AutoRect(11, 6, 21, 11), picture.ToImage(10, 10, 30, 20));
        Assert.Equal(new AutoRect(11, 6, 22, 12), picture.ToImage(11, 11, 31, 21));
        Assert.Equal(new AutoRect(10, 5, 40, 20), picture.ToImage(0, 0, 100, 100));
    }
}
