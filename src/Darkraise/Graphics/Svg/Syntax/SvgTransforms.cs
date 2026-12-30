// Origin: https://github.com/linebender/svgtypes/blob/v0.15.3/src/transform.rs
// Version: svgtypes 0.15.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Syntax;

/// <summary>Reads transform lists and <c>transform-origin</c>.</summary>
internal static class SvgTransforms
{
    // Rust's f32::EPSILON.
    private const double Smallest = 1.1920929e-7;

    internal static Matrix3x2D? Parse(string text)
    {
        var reader = new SvgReader(text);
        Matrix3x2D matrix = Matrix3x2D.Identity;
        while (!reader.IsDone())
        {
            if (!TryReadOne(ref reader, out Matrix3x2D next))
                return null;
            matrix *= next;
        }

        return matrix;
    }

    /// <summary>Whether a matrix has only finite numbers and leaves neither axis without a length.</summary>
    internal static bool IsValid(in Matrix3x2D m)
    {
        (double x, double y) = GetScale(m);
        return double.IsFinite(m.M11 + m.M12 + m.M21 + m.M22 + m.Tx + m.Ty) && x > Smallest && y > Smallest;
    }

    /// <summary>What resvg takes for a matrix's scale: the lengths of its rows.</summary>
    internal static (double X, double Y) GetScale(in Matrix3x2D m) =>
        (Math.Sqrt((m.M11 * m.M11) + (m.M12 * m.M12)), Math.Sqrt((m.M21 * m.M21) + (m.M22 * m.M22)));

    /// <summary>The two offsets of a <c>transform-origin</c>.</summary>
    internal static (SvgLength X, SvgLength Y)? ParseOrigin(string text)
    {
        var reader = new SvgReader(text);
        if (reader.AtEnd || !TryReadPosition(ref reader, out Position first))
            return null;
        Position second = default;
        bool hasSecond = false;
        if (!reader.AtEnd)
        {
            reader.SkipSeparator();
            if (!TryReadPosition(ref reader, out second))
                return null;
            hasSecond = true;
        }

        if (!reader.AtEnd)
        {
            reader.SkipSeparator();
            if (!reader.TryReadLength(out SvgLength z) || z.Unit == SvgUnit.Percent)
                return null;
        }

        if (!reader.IsDone())
            return null;
        if (!hasSecond)
            return first.IsHorizontal ? (first.Offset, SvgLength.Percent(50)) : (SvgLength.Percent(50), first.Offset);
        if (first.IsHorizontal && second.IsVertical)
            return (first.Offset, second.Offset);
        return first.IsVertical && second.IsHorizontal ? (second.Offset, first.Offset) : null;
    }

    private static bool TryReadPosition(ref SvgReader reader, out Position position)
    {
        reader.SkipSpaces();
        position = default;
        if (reader.TryTake("left"))
            position = new Position(SvgLength.Percent(0), true, false);
        else if (reader.TryTake("right"))
            position = new Position(SvgLength.Percent(100), true, false);
        else if (reader.TryTake("top"))
            position = new Position(SvgLength.Percent(0), false, true);
        else if (reader.TryTake("bottom"))
            position = new Position(SvgLength.Percent(100), false, true);
        else if (reader.TryTake("center"))
            position = new Position(SvgLength.Percent(50), true, true);
        else if (reader.TryReadLength(out SvgLength length))
            position = new Position(length, true, true);
        else
            return false;
        return true;
    }

    private static bool TryReadOne(ref SvgReader reader, out Matrix3x2D matrix)
    {
        matrix = Matrix3x2D.Identity;
        ReadOnlySpan<char> name = reader.TakeName();
        if (!reader.TryTakeAfterSpaces('('))
            return false;
        Span<double> n = stackalloc double[6];
        int count = 0;
        reader.SkipSpaces();
        while (count < 6 && reader.Current != ')')
        {
            if (!reader.TryReadListNumber(out n[count++]))
                return false;
            reader.SkipSpaces();
        }

        if (!reader.TryTake(')'))
            return false;
        reader.SkipSeparator();
        double radians = n[0] * Math.PI / 180;
        switch (name.ToString(), count)
        {
            case ("matrix", 6):
                matrix = new Matrix3x2D(n[0], n[2], n[1], n[3], n[4], n[5]);
                return true;
            case ("translate", 1 or 2):
                matrix = Matrix3x2D.Translation(n[0], n[1]);
                return true;
            case ("scale", 1 or 2):
                matrix = Matrix3x2D.Scale(n[0], count == 1 ? n[0] : n[1]);
                return true;
            case ("rotate", 1):
                matrix = Matrix3x2D.Rotation(radians);
                return true;
            case ("rotate", 3):
                matrix = Matrix3x2D.Rotation(radians, new PointD(n[1], n[2]));
                return true;
            case ("skewX", 1):
                matrix = new Matrix3x2D(1, Math.Tan(radians), 0, 1, 0, 0);
                return true;
            case ("skewY", 1):
                matrix = new Matrix3x2D(1, 0, Math.Tan(radians), 1, 0, 0);
                return true;
            default:
                return false;
        }
    }

    private readonly record struct Position(SvgLength Offset, bool IsHorizontal, bool IsVertical);
}
