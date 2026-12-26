using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class PictureCutoutTests
{
    [Fact]
    public void Cut_AnUncutPicture_KeepsBrightClothAndLeavesTheOpening()
    {
        DrawnPicture picture = OnGround()
            .Draw(IsFigure, (_, _) => (150, 90, 80, 255))
            // White cloth on average exactly as bright as the ground there, but not the ground: it has its own shade.
            .Draw(IsCloth, (x, y) => Shade(Ground(x, y), x % 40 < 20 ? 5 : -5));

        using PixelBuffer pixels = picture.Open();
        PictureMask figure = PictureCutout.Cut(pixels);

        int truth = 0;
        int wrong = 0;
        for (int y = 0; y < picture.Height; y++)
        {
            for (int x = 0; x < picture.Width; x++)
            {
                bool belongs = IsFigure(x + 0.5, y + 0.5);
                truth += belongs ? 1 : 0;
                wrong += belongs == figure[x, y] ? 0 : 1;
            }
        }

        Assert.InRange(wrong, 0, truth / 100);
        Assert.False(figure[150, 260]);
        Assert.True(figure[150, 160]);

        static bool IsCloth(double x, double y) => x > 110 && x < 190 && y > 130 && y < 190;
        static bool IsFigure(double x, double y) =>
            (Math.Pow((x - 150) / 80, 2) + Math.Pow((y - 200) / 150, 2) < 1) && !(x > 130 && x < 170 && y > 240 && y < 280);
    }

    [Fact]
    public void Cut_APictureWithTransparency_TakesItAsItIs()
    {
        using PixelBuffer pixels = new DrawnPicture(40, 30).Box(10, 5, 30, 25, grey: 255).Open();

        PictureMask figure = PictureCutout.Cut(pixels);

        Assert.Equal(20 * 20, figure.Count());
        Assert.True(figure[10, 5] && figure[29, 24]);
        Assert.False(figure[9, 5] || figure[30, 24] || figure[-1, 0] || figure[40, 0]);
    }

    [Fact]
    public void Cut_AGroundThatIsNotEven_IsRefusedInWords()
    {
        using PixelBuffer pixels = new DrawnPicture(80, 80)
            .Draw((_, _) => true, (x, y) => ((x / 8) + (y / 8)) % 2 == 0 ? (20, 20, 20, 255) : (230, 230, 230, 255))
            .Open();

        var error = Assert.Throws<MalformedFileException>(() => PictureCutout.Cut(pixels));

        Assert.Contains("ground", error.Message);
    }

    [Fact]
    public void Cut_APictureOfNothing_IsRefusedInWords()
    {
        using PixelBuffer pixels = OnGround().Open();

        var error = Assert.Throws<MalformedFileException>(() => PictureCutout.Cut(pixels));

        Assert.Contains("no figure", error.Message);
    }

    [Fact]
    public void Cut_AFewClearPixels_AreTransparencyToo()
    {
        using PixelBuffer pixels = new DrawnPicture(100, 100)
            .Draw((x, y) => !(x < 3 && y < 1), (_, _) => (90, 90, 90, 255))
            .Open();

        Assert.Equal(9_997, PictureCutout.Cut(pixels).Count());
    }

    private static DrawnPicture OnGround() => new DrawnPicture(300, 400).Draw((_, _) => true, Ground);

    private static (double, double, double, double) Ground(int x, int y)
    {
        double grey = 225 - (x * 0.05) - (y * 0.04) + ((x * 7919 + y * 104729) % 3);
        return (grey, grey, grey + 2, 255);
    }

    private static (double, double, double, double) Shade((double R, double G, double B, double A) colour, double by) =>
        (colour.R + by, colour.G + by, colour.B + by, colour.A);
}
