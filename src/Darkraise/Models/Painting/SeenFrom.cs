using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>Where the viewer of a picture saw the places of a figure: what <see cref="ReferenceCamera"/> draws, for one place.</summary>
[Experimental("DRMODEL001")]
internal readonly record struct SeenFrom
{
    private readonly double _sin;
    private readonly double _cos;
    private readonly double _distance;
    private readonly double _eyeRow;

    /// <param name="turn">How far the viewer has walked round the figure, as in <see cref="ReferenceView.Turn"/>.</param>
    /// <param name="references">Where the viewer stands; without it, so far away that nothing looks larger for being near.</param>
    public SeenFrom(double turn, ReferenceSet? references)
    {
        (_sin, _cos) = Math.SinCos(turn * Math.PI / 180);
        _distance = references?.Distance ?? double.PositiveInfinity;
        _eyeRow = references?.EyeRow ?? 0;
    }

    /// <summary>The way from the figure's middle to the viewer.</summary>
    public Spot Way => new(_sin, -_cos, 0);

    /// <summary>The way from a place of the figure to the viewer.</summary>
    public Spot WayFrom(Spot place)
    {
        if (double.IsInfinity(_distance))
            return Way;
        (double x, double y, double row) = ((_sin * _distance) - place.X, (-_cos * _distance) - place.Y, _eyeRow - place.R);
        double length = Math.Sqrt((x * x) + (y * y) + (row * row));
        return length > 0 ? new Spot(x / length, y / length, row / length) : Way;
    }

    /// <summary>Where a place is seen: the column from the figure's middle, and the row.</summary>
    public (double X, double Row) Of(Spot place)
    {
        // What is as near as the viewer is not seen; far figures keep every place well before that.
        double larger = 1 / Math.Max(1 - (Spot.Dot(place, Way) / _distance), 0.01);
        return (((place.X * _cos) + (place.Y * _sin)) * larger, _eyeRow + ((place.R - _eyeRow) * larger));
    }
}
