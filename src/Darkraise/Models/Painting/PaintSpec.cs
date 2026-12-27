using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>What a parts file says about the painting of the whole figure.</summary>
/// <param name="Sheet">The side of the sheet in texels.</param>
/// <param name="Face">Where the face is in one of the pictures, or null.</param>
/// <param name="Shade">The corner shade of all parts that have none of their own.</param>
[Experimental("DRMODEL001")]
internal sealed record PaintSpec(int Sheet, FaceBox? Face, ShadeSpec Shade)
{
    /// <summary>The least width and height of an area, in dots.</summary>
    private const double LeastSide = 0.1;

    private static readonly CountKey SheetKey = new(
        "sheet",
        512,
        4096,
        "2048",
        "The side of the one picture all parts have their colours from, in texels; a multiple of 4. 4096 has four times the texels, and painting them takes that much longer."
    );
    private static readonly FormatKey FaceKey = new(
        "face",
        """{ "view": "front", "from": [x, r], "to": [x, r] }""",
        "Where the face is in the picture of a view: its left top and right bottom corner, x in dots from the figure's middle, to the left of it in the picture below 0 from every side, which is the picture's column less the view's centre, and r the row. Every small field of the picture's face is looked for in the figure, so that a face without its eyes is told. The number is the difference 95 of 100 fields stay under: one eye or a mouth alone can be missing and it still holds, and in a box with a side under 60 dots both eyes can, so read what is told as worst and look at the face enlarged. The box is at least 8 dots a side. Without it no face is compared."
    );
    private static readonly FormatKey View = new("view", "", "");
    private static readonly FormatKey From = new("from", "", "");
    private static readonly FormatKey To = new("to", "", "");

    public static readonly FormatKey[] Keys = [SheetKey, ShadeSpec.Key, FaceKey];

    /// <summary>What holds when a file says nothing.</summary>
    public static PaintSpec Usual { get; } = new(TextureLayout.UsualSize, null, default);

    public static PaintSpec Read(FileNode node, Func<FileNode, Vector3> colourOf)
    {
        node.Allow([.. Keys.Select(key => key.Name)]);
        int sheet = SheetKey.Read(node) ?? Usual.Sheet;
        if (sheet % TextureLayout.Cell != 0)
            throw SheetKey.Need(node).Refuse($"a multiple of {TextureLayout.Cell} is expected here");
        return new PaintSpec(
            sheet,
            FaceKey.Find(node) is FileNode face ? ReadFace(face) : null,
            ShadeSpec.Key.Find(node) is FileNode shade ? ShadeSpec.Read(shade, colourOf, default) : default
        );
    }

    private static FaceBox ReadFace(FileNode node)
    {
        node.Allow(View.Name, From.Name, To.Name);
        (double left, double top, double right, double bottom) = ReadArea(node);
        return new FaceBox(View.Need(node).String(), left, top, right, bottom);
    }

    /// <summary>Reads an area of what is seen from one side from the keys <c>from</c> and <c>to</c>.</summary>
    public static (double Left, double Top, double Right, double Bottom) ReadArea(FileNode node)
    {
        (double left, double top) = ReadCorner(From.Need(node));
        FileNode end = To.Need(node);
        (double right, double bottom) = ReadCorner(end);
        if (!(left < right && top < bottom))
            throw end.Refuse("this has to lie to the right of and below 'from'");
        return right - left >= LeastSide && bottom - top >= LeastSide
            ? (left, top, right, bottom)
            : throw end.Refuse($"the area from 'from' to here is less than {LeastSide} dots wide or high");
    }

    private static (double X, double Row) ReadCorner(FileNode node)
    {
        FileNode[] both = node.Items(2, 2);
        const double Far = ReferenceSet.FarthestDot;
        return (both[0].Number(-Far, Far), both[1].Number(-Far, Far));
    }
}
