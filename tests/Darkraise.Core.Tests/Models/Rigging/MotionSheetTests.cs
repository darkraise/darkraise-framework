using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rigging;

namespace Darkraise.Tests.Models.Rigging;

public sealed class MotionSheetTests
{
    private const byte Ground = 190;

    [Fact]
    public void Draw_ShowsEightMomentsFromTheFrontAndFromTheLeft_AllOfThemWhole()
    {
        // The arm swings to the front and back again, and at 90 degrees it is far out of the figure at rest.
        Model model = new MovedFigure { Swing = 90, Pivot = (0, 0, 40) }
            .Column("post", MovedFigure.Still, 0, 0, 6, 40, 200)
            .Column("arm", MovedFigure.Swinging, 0, 0, 4, 40, 160)
            .Build();

        using PixelBuffer sheet = MotionSheet.Draw(model, model.Animations[0], 300);

        Assert.Equal((2 * 300) + 6, sheet.Height);
        int side = (sheet.Width - (7 * 6)) / 8;
        int[] filled = [.. Enumerable.Range(0, 8).Select(i => Filled(i * (side + 6), side, 306))];
        // Out to the front is the picture's left, so the fifth moment, half a clip on, fills the most.
        Assert.Equal(4, Array.IndexOf(filled, filled.Max()));
        Assert.True(filled[4] > filled[0] * 1.3, string.Join(", ", filled));
        Assert.InRange(filled[2], (filled[6] * 0.9) - 1, (filled[6] * 1.1) + 1);
        for (int y = 306; y < 606; y++)
        for (int i = 0; i < 8; i++)
            Assert.Equal((Ground, Ground), (Green(i * (side + 6), y), Green((i * (side + 6)) + side - 1, y)));

        int Filled(int left, int width, int top) =>
            Enumerable.Range(top, 300).Sum(y => Enumerable.Range(left, width).Count(x => Green(x, y) != Ground));

        byte Green(int x, int y) => sheet.GetRow(0, y)[(x * 4) + 1];
    }

    [Fact]
    public void Draw_AModelOfNothing_IsRefused() =>
        Assert.Throws<ArgumentException>(() => MotionSheet.Draw(new Model(), new ModelAnimation()));
}
