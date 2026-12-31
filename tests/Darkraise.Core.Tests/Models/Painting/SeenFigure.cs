using Darkraise.IO;
using Darkraise.Models.Building;
using Darkraise.Tests.Models.Building;
using Darkraise.Tests.Models.Comparing;

namespace Darkraise.Tests.Models.Painting;

/// <summary>Painted figures whose files name pictures a test draws: 200 dots wide and high, the figure's middle at column 100.</summary>
internal static class SeenFigure
{
    /// <summary>A block 60 dots wide and 40 deep, from row 100 to 180.</summary>
    public const string Block =
        """ "name": "a", "shape": "loft", "rows": { "100": [-30, 30, -20, 20], "180": [-30, 30, -20, 20] } """;

    private static readonly DrawnPicture Post = Plain();

    /// <summary>A picture of the block from the front or the back, in one colour, on nothing.</summary>
    public static DrawnPicture Plain(double red = 200, double green = 200, double blue = 210) =>
        new DrawnPicture(200, 200).Draw((x, y) => x > 60 && x < 140 && y > 90 && y < 190, (_, _) => (red, green, blue, 255));

    /// <summary>A box of one colour, its edges typed as a file types them: columns from the figure's middle, and rows.</summary>
    public static DrawnPicture Patch(
        this DrawnPicture picture,
        double left,
        double top,
        double right,
        double bottom,
        (double R, double G, double B) colour
    ) =>
        picture.Draw(
            (x, y) => x - 100 > left && x - 100 < right && y > top && y < bottom,
            (_, _) => (colour.R, colour.G, colour.B, 255)
        );

    /// <summary>A file with the views front and back, seen from so far away that nothing looks larger for being near.</summary>
    public static string Text(params ReadOnlySpan<string> parts) => TextFrom(""" "distance": 100000 """, parts);

    /// <summary>The same with the keys that say where the viewer stands.</summary>
    public static string TextFrom(string viewer, params ReadOnlySpan<string> parts) =>
        PaintedFigure
            .Text(parts)
            .Replace(
                Figures.Views,
                $$"""
                "views": { "metresPerDot": 0.01, "groundRow": 200, {{viewer}},
                  "front": { "picture": "front.png", "centre": 100 }, "back": { "picture": "back.png", "centre": 100 } }
                """,
                StringComparison.Ordinal
            );

    /// <summary>Paints a figure; every picture its file names is <paramref name="front"/>, but the back's is plain.</summary>
    public static PaintedFigure Paint(DrawnPicture front, params ReadOnlySpan<string> parts) => Open(front, Text(parts));

    public static PaintedFigure PaintFrom(string viewer, DrawnPicture front, params ReadOnlySpan<string> parts) =>
        Open(front, TextFrom(viewer, parts));

    private static PaintedFigure Open(DrawnPicture front, string text) =>
        PaintedFigure.Read(text, path => ByteSource.FromMemory((path == "back.png" ? Post : front).Png()));
}
