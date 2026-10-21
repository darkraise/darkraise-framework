using System.Globalization;

namespace Darkraise.Win32UI.Automation.Types;

/// <summary>
/// Flexible coordinate that can be absolute, relative, or fractional.
/// Inspired by LibreAutomate's Coord type.
/// </summary>
public readonly struct Coord
{
    readonly int _value;
    readonly CoordType _type;
    readonly double _fraction;

    Coord(int value, CoordType type)
    {
        _value = value;
        _type = type;
        _fraction = 0;
    }

    Coord(double fraction)
    {
        _value = 0;
        _type = CoordType.Fraction;
        _fraction = fraction;
    }

    /// <summary>Absolute coordinate value.</summary>
    public static Coord Absolute(int value) => new(value, CoordType.Absolute);

    /// <summary>Coordinate relative to center.</summary>
    public static Coord Center => new(0, CoordType.Center);

    /// <summary>Fractional coordinate (0.0 = left/top, 1.0 = right/bottom, 0.5 = center).</summary>
    public static Coord Fraction(double value) => new(value);

    /// <summary>Reverse coordinate (from right/bottom edge).</summary>
    public static Coord Reverse(int value) => new(value, CoordType.Reverse);

    public static implicit operator Coord(int value) => Absolute(value);

    public static implicit operator Coord(double value) => Fraction(value);

    /// <summary>
    /// Resolves this coordinate to an absolute pixel value within a range.
    /// </summary>
    public int Resolve(int rangeStart, int rangeSize) =>
        _type switch
        {
            CoordType.Absolute => rangeStart + _value,
            CoordType.Center => rangeStart + rangeSize / 2,
            CoordType.Fraction => rangeStart + (int)(_fraction * rangeSize),
            CoordType.Reverse => rangeStart + rangeSize - _value,
            _ => rangeStart + _value,
        };

    public override string ToString() =>
        _type switch
        {
            CoordType.Absolute => _value.ToString(CultureInfo.InvariantCulture),
            CoordType.Center => "center",
            CoordType.Fraction => string.Create(CultureInfo.InvariantCulture, $"{_fraction:F2}f"),
            CoordType.Reverse => string.Create(CultureInfo.InvariantCulture, $"-{_value}"),
            _ => _value.ToString(CultureInfo.InvariantCulture),
        };
}

public enum CoordType
{
    Absolute,
    Center,
    Fraction,
    Reverse,
}
