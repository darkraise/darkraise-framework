using Darkraise.Css;

namespace Darkraise.Layout;

/// <summary>
/// Free space as Chrome divides it, in whole units of 1/64 device pixel. A part is cut toward zero.
/// </summary>
internal readonly struct LayoutUnits(double devicePixelRatio)
{
    internal LayoutUnits(ComputedStyle style)
        : this(style.Lengths.DevicePixelRatio) { }

    internal float PerPixel { get; } = (float)(64 * devicePixelRatio);

    // A sum of sizes is off a whole unit by a float's error only, so the nearest one is meant.
    internal long Count(double pixels) => (long)Math.Round(Math.Clamp(pixels * PerPixel, int.MinValue, int.MaxValue));

    internal float Pixels(long units) => (float)(units / (double)PerPixel);

    // The least whole number of units that holds the pixels.
    internal float Whole(double pixels) => (float)(Math.Ceiling(pixels * PerPixel - 1e-3) / PerPixel);

    internal float Part(double pixels, int parts) => Pixels(Count(pixels) / parts);
}

/// <summary>
/// The shares of a free space that is not negative: what a division leaves over goes out one unit at a time, spread evenly over
/// the parts, so that the shares fill it (Chrome's LayoutUnitDiffuser). The default value shares nothing.
/// </summary>
internal struct SpaceShares
{
    private readonly LayoutUnits _units;
    private readonly long _whole;
    private readonly long _rest;
    private readonly int _parts;
    private int _left;
    private long _given;
    private long _next;

    internal SpaceShares(LayoutUnits units, double pixels, int parts)
    {
        _units = units;
        (_whole, _rest) = Math.DivRem(units.Count(pixels), parts);
        _parts = _left = parts;
        _next = parts;
    }

    // Nothing once every part has had its share.
    internal float Next()
    {
        if (_left == 0)
            return 0;
        _left--;
        _given += 2 * _rest;
        if (_given < _next)
            return _units.Pixels(_whole);
        _next += 2L * _parts;
        return _units.Pixels(_whole + 1);
    }
}
