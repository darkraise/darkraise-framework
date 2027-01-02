// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/units.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Syntax;

namespace Darkraise.Graphics.Svg.Scene;

internal sealed partial class SvgConverter
{
    private const double PixelsPerInch = 96;
    private const double DefaultFontSize = 12;

    private static double ToUser(SvgLength length, SvgNode node, string attribute, State state)
    {
        double n = length.Number;
        switch (length.Unit)
        {
            case SvgUnit.Em:
                return n * GetFontSize(node);
            case SvgUnit.Ex:
                return n * GetFontSize(node) / 2;
            case SvgUnit.Percent:
                state.Influence.AddView();
                double width = state.ViewBox.Width,
                    height = state.ViewBox.Height;
                double whole = attribute switch
                {
                    "cx" or "dx" or "fx" or "markerWidth" or "refX" or "rx" or "width" or "x" or "x1" or "x2" => width,
                    "cy" or "dy" or "fy" or "markerHeight" or "refY" or "ry" or "height" or "y" or "y1" or "y2" => height,
                    _ => Math.Sqrt(((width * width) + (height * height)) / 2),
                };
                return whole * n / 100;
            default:
                return ToPixels(length);
        }
    }

    // An absolute length in pixels.
    private static double ToPixels(SvgLength length) =>
        length.Number
        * length.Unit switch
        {
            SvgUnit.In => PixelsPerInch,
            SvgUnit.Cm => PixelsPerInch / 2.54,
            SvgUnit.Mm => PixelsPerInch / 25.4,
            SvgUnit.Pt => PixelsPerInch / 72,
            SvgUnit.Pc => PixelsPerInch / 6,
            _ => 1,
        };

    /// <summary>A length of the element itself, in its coordinates.</summary>
    private static double GetLength(SvgNode node, string attribute, State state, SvgLength otherwise) =>
        ToUser(node.GetLength(attribute) ?? otherwise, node, attribute, state);

    private static double GetLength(SvgNode node, string attribute, State state) => GetLength(node, attribute, state, default);

    /// <summary>A length where a percentage is a share of one if the box of a shape is the unit.</summary>
    private static double GetLength(SvgNode node, string attribute, bool isBoxRelative, State state, SvgLength otherwise)
    {
        SvgLength length = node.GetLength(attribute) ?? otherwise;
        return isBoxRelative && length.Unit == SvgUnit.Percent ? length.Number / 100 : ToUser(length, node, attribute, state);
    }

    /// <summary>A length of the nearest element that has one.</summary>
    private static double FindLength(SvgNode node, string attribute, State state, double otherwise)
    {
        SvgNode? owner = node.Ancestors.FirstOrDefault(outer => outer.Has(attribute));
        return owner?.GetLength(attribute) is { } length ? ToUser(length, owner, attribute, state) : otherwise;
    }

    private static bool IsBoxRelative(string? units, bool otherwise) =>
        units switch
        {
            "objectBoundingBox" => true,
            "userSpaceOnUse" => false,
            _ => otherwise,
        };

    private static double GetFontSize(SvgNode node)
    {
        double size = DefaultFontSize;
        var unknown = new Stack<SvgNode>();
        foreach (SvgNode outer in node.Ancestors)
        {
            if (outer.FontSize is { } known)
            {
                size = known;
                break;
            }

            unknown.Push(outer);
        }

        while (unknown.TryPop(out SvgNode? next))
        {
            if (next.Get("font-size") is { } text)
                size = GetFontSize(text, size);
            next.FontSize = size;
        }

        return size;
    }

    // The size that a value comes to inside an element with another.
    private static double GetFontSize(string text, double outer) =>
        SvgLength.Parse(text) switch
        {
            { Unit: SvgUnit.Em } em => em.Number * outer,
            { Unit: SvgUnit.Ex } ex => ex.Number * outer / 2,
            { Unit: SvgUnit.Percent } share => share.Number * outer / 100,
            { } length => ToPixels(length),
            null => outer
                * Math.Pow(
                    1.2,
                    text switch
                    {
                        "xx-small" => -3,
                        "x-small" => -2,
                        "small" or "smaller" => -1,
                        "large" or "larger" => 1,
                        "x-large" => 2,
                        "xx-large" => 3,
                        _ => 0,
                    }
                ),
        };
}
