using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

/// <summary>A red body in rows 20 to 219, seen whole from the front, and from the left on a picture that ends at row 120.</summary>
public sealed class ComparisonSheetTests
{
    /// <summary>The rows 15 to 224, so that a dot of the sheet is one of the pictures.</summary>
    private const int Height = 210;

    [Fact]
    public void Draw_ATallPictureBesideAShortOne_IsShownWhole()
    {
        using PixelBuffer sheet = Draw(inColour: false);

        Assert.Equal((60, 60, 60), At(sheet, 25, 215 - 15));
        // The short picture shows the figure to its end, and below it nothing.
        int left = 50 + ComparisonSheet.Gap;
        Assert.Equal((60, 60, 60), At(sheet, left + 15, 110 - 15));
        Assert.Equal((40, 40, 42), At(sheet, left + 15, 130 - 15));
    }

    [Fact]
    public void Draw_InColour_ShowsTheModelsOwn()
    {
        const int Below = Height + ComparisonSheet.Gap;
        using PixelBuffer grey = Draw(inColour: false);
        using PixelBuffer coloured = Draw(inColour: true);

        (int r, int g, int b) = At(coloured, 25, Below + 100);
        Assert.True(r > 120 && g < 90 && b < 90, $"{r}, {g}, {b}");
        (r, g, b) = At(grey, 25, Below + 100);
        Assert.InRange(Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)), 0, 12);
        Assert.Equal(At(grey, 25, 100), At(coloured, 25, 100));
    }

    [Fact]
    public void Draw_AWidePictureBesideAHighOne_TakesNoMoreThanEither()
    {
        // Together they would span 13,500 columns by 40,000 rows, more than any picture may have.
        byte[] front = new DrawnPicture(13_500, 60).Box(6_740, 10, 6_760, 50).Png();
        byte[] back = new DrawnPicture(60, 40_000).Box(20, 10, 40, 39_990).Png();
        ReferenceSet references = ReferenceSet.Read(
            Encoding.UTF8.GetBytes(
                """
                { "metresPerDot": 0.0001, "groundRow": 39990, "distance": 1000000, "eyeRow": 30,
                  "front": { "picture": "front", "centre": 6750 }, "back": { "picture": "back", "centre": 30 } }
                """
            ),
            name => ByteSource.FromMemory(name == "front" ? front : back)
        );
        Model model = new MadeFigure(220).Box("body", -0.1, 0.1, -0.1, 0.1, -179, 220).Build();

        using PixelBuffer sheet = ComparisonSheet.Draw(model, references, OutlineComparison.Compare(model, references), 400);

        Assert.Equal((3 * 400) + (2 * ComparisonSheet.Gap), sheet.Height);
    }

    private static PixelBuffer Draw(bool inColour)
    {
        byte[] front = new DrawnPicture(160, 240).Box(60, 20, 100, 220).Png();
        byte[] left = new DrawnPicture(160, 121).Box(70, 20, 90, 121).Png();
        ReferenceSet references = ReferenceSet.Read(
            Encoding.UTF8.GetBytes(
                """
                { "metresPerDot": 0.01, "groundRow": 220,
                  "front": { "picture": "front", "centre": 80 }, "left": { "picture": "left", "centre": 80 } }
                """
            ),
            name => ByteSource.FromMemory(name == "front" ? front : left)
        );
        Model model = new MadeFigure(220).Box("body", -20, 20, -10, 10, 20, 220).Coloured(190, 40, 40).Build();
        return ComparisonSheet.Draw(model, references, OutlineComparison.Compare(model, references), Height, inColour);
    }

    private static (int, int, int) At(PixelBuffer picture, int x, int y)
    {
        ReadOnlySpan<byte> pixel = picture.GetRow(0, y).Slice(x * 4, 4);
        return (pixel[0], pixel[1], pixel[2]);
    }
}
