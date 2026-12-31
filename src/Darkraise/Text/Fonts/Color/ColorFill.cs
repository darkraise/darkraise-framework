using System.Numerics;

namespace Darkraise.Text.Fonts.Color;

// What a colour glyph fills an area with, in font units.
internal abstract record ColorFill;

internal sealed record SolidFill(PaletteColor Color) : ColorFill;

// The colours' lines run at a right angle to the way from Start to Turn.
internal sealed record LinearFill(Vector2 Start, Vector2 End, Vector2 Turn, ColorLine Line) : ColorFill;

internal sealed record RadialFill(Vector2 Start, float StartRadius, Vector2 End, float EndRadius, ColorLine Line) : ColorFill;

// The angles are in half turns, counter-clockwise from the x axis.
internal sealed record SweepFill(Vector2 Center, float StartAngle, float EndAngle, ColorLine Line) : ColorFill;

// The stops lie in the order of their offsets, which may be outside 0 to 1.
internal sealed record ColorLine(ColorExtend Extend, ColorStop[] Stops);

internal enum ColorExtend
{
    Pad,
    Repeat,
    Reflect,
}

internal readonly record struct ColorStop(float Offset, PaletteColor Color);

internal readonly record struct PaletteColor(int Entry, float Alpha)
{
    // The entry that stands for the colour of the text.
    public const int Foreground = 0xFFFF;
}
