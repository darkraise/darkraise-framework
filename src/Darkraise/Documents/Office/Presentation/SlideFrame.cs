using System.Globalization;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Presentation;

/// <summary>Where a shape is, and for a group how the places inside it are measured.</summary>
/// <param name="Box">The place in points.</param>
/// <param name="Inner">The same place as the shapes of the group measure it.</param>
internal readonly record struct SlideFrame(SlideBox Box, SlideBox Inner)
{
    internal const double UnitsPerPoint = 12700;

    /// <summary>Reads an <c>xfrm</c>.</summary>
    internal static SlideFrame? Read(PartReader xml)
    {
        (double X, double Y)? offset = null,
            size = null,
            innerOffset = null,
            innerSize = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "off":
                    offset = Pair("x", "y");
                    break;
                case "ext":
                    size = Pair("cx", "cy");
                    break;
                case "chOff":
                    innerOffset = Pair("x", "y");
                    break;
                case "chExt":
                    innerSize = Pair("cx", "cy");
                    break;
            }
        }

        if (offset is not { } at || size is not { } length)
            return null;
        var box = new SlideBox(at.X, at.Y, length.X, length.Y);
        return new SlideFrame(
            box,
            innerOffset is { } first && innerSize is { } extent ? new SlideBox(first.X, first.Y, extent.X, extent.Y) : box
        );

        (double, double) Pair(string x, string y) => (Length(xml.Get(x)), Length(xml.Get(y)));
    }

    private static double Length(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double units) && Math.Abs(units) < 1e12
            ? units / UnitsPerPoint
            : 0;

    /// <summary>Where a place in the group is outside of it.</summary>
    internal SlideBox Place(SlideBox box)
    {
        double across = Inner.Width == 0 ? 1 : Box.Width / Inner.Width,
            down = Inner.Height == 0 ? 1 : Box.Height / Inner.Height;
        return new SlideBox(
            Box.Left + (box.Left - Inner.Left) * across,
            Box.Top + (box.Top - Inner.Top) * down,
            box.Width * across,
            box.Height * down
        );
    }
}
