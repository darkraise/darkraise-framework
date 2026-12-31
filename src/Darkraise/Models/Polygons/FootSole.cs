using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>What a foot stands on, so that it rolls over its ball and its heel in place of turning about its ankle.</summary>
[Experimental("DRMODEL001")]
internal sealed class FootSole
{
    // As the checks of feet have it: the points a foot holds by more than half, within this share of the height of the lowest.
    private const double Near = 0.01;

    // The toes stay flat until the heel is up by this many degrees, and go along with this share of what comes after.
    private const double Flat = 35;
    private const double AfterFlat = 0.6;

    // It is followed how a foot rolls from flat to this many degrees either way, one at a time.
    private const int Most = 90;

    // Each point of the sole from the ankle, how much of it goes with the toes, and how much with neither foot nor toes.
    private readonly (Double3 Place, double Toes, double Shin)[] _points;

    // From the ankle: where the toes hang on.
    private readonly Double3 _joint;

    // Where the ankle is for each degree, from the toes farthest up to farthest down, when the foot rolls and does not slide.
    private readonly Double3[] _rolled = new Double3[(2 * Most) + 1];

    private FootSole((Double3 Place, double Toes, double Shin)[] points, Double3? joint)
    {
        _points = points;
        _joint = joint ?? default;
        Low = points.Length == 0 ? 0 : points.Min(point => point.Place.Z);
        foreach (int way in (int[])[-1, 1])
        {
            Double3[] now = Turned(0);
            for (int pitch = way; Math.Abs(pitch) <= Most; pitch += way)
            {
                // What carries the foot from one degree to the next, the lowest of both, stays where it is.
                Double3[] next = Turned(pitch);
                int carries = 0;
                for (int point = 1; point < now.Length; point++)
                    carries = now[point].Z + next[point].Z < now[carries].Z + next[carries].Z ? point : carries;
                _rolled[Most + pitch] = _rolled[Most + pitch - way] + ((now[carries] - next[carries]) with { Z = 0 });
                now = next;
            }
        }
    }

    // A foot without a skin rolls over the joint of its toes.
    private Double3[] Turned(int pitch)
    {
        var foot = DoubleTurn.About('x', pitch);
        var toes = DoubleTurn.About('x', OfToes(pitch));
        return _points.Length == 0
            ? [foot.Turned(_joint)]
            : [.. _points.Select(point => PlaceOf(point, foot, toes, new DoubleTurn(0, 0, 0, 1)))];
    }

    /// <summary>By how many degrees the toes point down with the foot: they stay flat while the heel comes up, as far as they go.</summary>
    public static double OfToes(double pitch) => pitch > 0 ? Math.Max(0, pitch - Flat) * AfterFlat : pitch;

    public static FootSole Of(PolygonMesh mesh, int foot, int toe)
    {
        PolygonSkin skin = mesh.Skin!;
        var ankle = new Double3(skin.Bones[foot].Place);
        bool[] isFoot = Below(foot);
        bool[] isToe = Below(toe);
        var held = new List<(Double3 Place, double Toes, double Shin)>();
        (float low, float high) = (float.MaxValue, float.MinValue);
        for (int point = 0; point < mesh.Points.Length; point++)
        {
            Vector3 place = mesh.Points.Span[point];
            (low, high) = (MathF.Min(low, place.Z), MathF.Max(high, place.Z));
            (double all, double toes) = (0, 0);
            FourWeights four = PolygonSkin.Of(skin.Weights.Span[point]);
            foreach ((int bone, float weight) in four)
            {
                all += isFoot[bone] ? weight : 0;
                toes += isToe[bone] ? weight : 0;
            }

            if (all > 0.5)
                held.Add((new Double3(place) - ankle, toes, 1 - all));
        }

        double lowest = held.Count == 0 ? 0 : held.Min(point => point.Place.Z);
        return new FootSole(
            [.. held.Where(point => point.Place.Z <= lowest + (Near * (high - low)))],
            toe < 0 ? null : new Double3(skin.Bones[toe].Place) - ankle
        );

        bool[] Below(int top)
        {
            bool[] below = new bool[skin.Bones.Count];
            foreach (int bone in PolygonSkin.ParentsFirst(skin.Bones))
                below[bone] = bone == top || (skin.Bones[bone].Parent is int parent and >= 0 && below[parent]);
            return below;
        }
    }

    /// <summary>How high the sole is at rest, from the ankle; 0 when no point goes with the foot.</summary>
    public double Low { get; }

    /// <summary>How far the ankle goes, over the ground, from where it is with the foot laid flat when it rolls to a pitch.</summary>
    /// <param name="pitch">By how many degrees the toes point down.</param>
    /// <param name="flat">How the foot is turned but for that.</param>
    public Double3 Rolled(double pitch, DoubleTurn flat)
    {
        double at = Math.Clamp(pitch, -Most, Most) + Most;
        int before = Math.Min((int)at, (2 * Most) - 1);
        Double3 way = (_rolled[before] * (before + 1 - at)) + (_rolled[before + 1] * (at - before));
        return flat.Turned(way) with { Z = 0 };
    }

    /// <summary>How high the lowest point of the sole is from the ankle, with the foot, its toes and the shin turned so.</summary>
    public double Lowest(DoubleTurn foot, DoubleTurn toes, DoubleTurn shin)
    {
        double lowest = _points.Length == 0 ? 0 : double.PositiveInfinity;
        foreach ((Double3, double, double) point in _points)
            lowest = Math.Min(lowest, PlaceOf(point, foot, toes, shin).Z);
        return lowest;
    }

    private Double3 PlaceOf((Double3 Place, double Toes, double Shin) point, DoubleTurn foot, DoubleTurn toes, DoubleTurn shin) =>
        (foot.Turned(point.Place) * (1 - point.Toes - point.Shin))
        + ((foot.Turned(_joint) + toes.Turned(point.Place - _joint)) * point.Toes)
        + (shin.Turned(point.Place) * point.Shin);
}
