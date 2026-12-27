using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class ModelSheetTests
{
    [Fact]
    public void Draw_ShowsEverySideAtOneScale()
    {
        Model model = new MadeFigure(100).Box("box", -10, 30, -5, 5, 0, 100).Build();

        using PixelBuffer sheet = ModelSheet.Draw(model, [0, 90], 224);

        // 200 pixels for 100 dots: 80 wide from the front, 20 from the side, each with 12 pixels round it.
        Assert.InRange(sheet.Width, 80 + 20 + 48 + 6, 80 + 20 + 48 + 8);
        ReadOnlySpan<byte> row = sheet.GetRow(0, 112);
        Assert.Equal(190, row[(4 * 4) + 1]);
        Assert.NotEqual(190, row[(50 * 4) + 1]);
        Assert.Equal(40, row[(107 * 4) + 1]);
        Assert.NotEqual(190, row[(132 * 4) + 1]);
        Assert.Equal(190, sheet.GetRow(0, 5)[(50 * 4) + 1]);
    }

    [Fact]
    public void Draw_InColour_ShowsTheModelsOwn()
    {
        Model model = new MadeFigure(100).Box("box", -10, 30, -5, 5, 0, 100).Coloured(190, 40, 40).Build();

        using PixelBuffer sheet = ModelSheet.Draw(model, [0], 224, inColour: true);

        // Blue first.
        ReadOnlySpan<byte> pixel = sheet.GetRow(0, 112).Slice(50 * 4, 4);
        Assert.True(pixel[2] > 120 && pixel[1] < 90 && pixel[0] < 90, $"{pixel[2]}, {pixel[1]}, {pixel[0]}");
    }

    [Fact]
    public void Draw_AModelOfNothing_IsRefused() => Assert.Throws<ArgumentException>(() => ModelSheet.Draw(new Model()));
}
