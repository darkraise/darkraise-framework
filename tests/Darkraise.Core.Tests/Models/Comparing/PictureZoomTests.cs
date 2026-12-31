using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class PictureZoomTests
{
    private static readonly byte[] Picture = new DrawnPicture(100, 80).Box(30, 20, 70, 60).Png();

    [Fact]
    public void Draw_EnlargesByWholeDotsAndTintsWhatIsNoFigure()
    {
        ReferenceView view = Set(0).Views[0];

        using PixelBuffer zoom = PictureZoom.Draw(view, new RectI(20, 10, 40, 30));

        // 1,200 dots over 40 columns: 30 a dot, beside margins of 64 and 30 for the scales.
        Assert.Equal(((40 * 30) + 128, (30 * 30) + 60), (zoom.Width, zoom.Height));
        Assert.Equal((60, 60, 60), At(zoom, 64 + (10 * 30), 30 + (10 * 30)));
        Assert.NotEqual((60, 60, 60), At(zoom, 64 + (10 * 30) - 1, 30 + (10 * 30)));
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(180, 50)]
    public void Draw_MarksTheMiddleBelow(double turn, int middle)
    {
        ReferenceView view = Set(turn).Views[0];

        using PixelBuffer zoom = PictureZoom.Draw(view, new RectI(40, 30, 20, 20));

        Assert.Equal((0, 0, 0), At(zoom, 64 + ((middle - 40) * 60), 30 + (20 * 60)));
        // The number under it: a nought, whose middle is empty.
        Assert.Equal((255, 255, 255), At(zoom, 64 + ((middle - 40) * 60), 30 + (20 * 60) + 14));
    }

    [Fact]
    public void Draw_BesideThePicture_IsRefused() =>
        Assert.Throws<ArgumentException>(() => PictureZoom.Draw(Set(0).Views[0], new RectI(100, 0, 10, 10)));

    [Fact]
    public void DrawBeside_ShowsTheSamePlaceOfTheModelInItsColours()
    {
        ReferenceSet set = Set(0);
        Model model = new MadeFigure(60).Box("box", -20, 20, -5, 5, 20, 60).Coloured(190, 40, 40).Build();

        using PixelBuffer zoom = PictureZoom.DrawBeside(model, set, set.Views[0], new RectI(20, 10, 40, 30));

        // 900 dots over 40 columns: 22 a dot, and the second piece begins where the first ends.
        const int Panel = (40 * 22) + 128;
        Assert.Equal((2 * Panel, (30 * 22) + 60), (zoom.Width, zoom.Height));
        (int x, int y) = (64 + (20 * 22) + 5, 30 + (20 * 22) + 5);
        Assert.Equal((60, 60, 60), At(zoom, x, y));
        (int r, int g, int b) = At(zoom, Panel + x, y);
        Assert.True(r > 120 && g < 90 && b < 90, $"{r}, {g}, {b}");
        Assert.Equal((190, 190, 192), At(zoom, Panel + 64 + 5, y));
    }

    [Fact]
    public void Cutout_ReadAsAPicture_IsTheSameFigure()
    {
        ReferenceView view = Set(0).Views[0];

        using PixelBuffer cutout = view.DrawCutout();

        PictureMask again = PictureCutout.Cut(cutout);
        for (int y = 0; y < view.Height; y++)
            Assert.True(view.Figure.GetRow(y).SequenceEqual(again.GetRow(y)));
    }

    private static ReferenceSet Set(double turn) =>
        ReferenceSet.Read(
            System.Text.Encoding.UTF8.GetBytes(
                $$"""
                { "metresPerDot": 0.01, "groundRow": 60, "front": { "picture": "p", "centre": 50, "turn": {{turn}},
                  "fill": [[[70, 20], [80, 20], [80, 60], [70, 60]]] } }
                """
            ),
            _ => ByteSource.FromMemory(Picture)
        );

    private static (int, int, int) At(PixelBuffer picture, int x, int y)
    {
        ReadOnlySpan<byte> pixel = picture.GetRow(0, y).Slice(x * 4, 4);
        return (pixel[0], pixel[1], pixel[2]);
    }
}
