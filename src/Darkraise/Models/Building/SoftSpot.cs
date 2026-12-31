using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>A place that something is done softly round: read once for bumps and for spots of colour.</summary>
[Experimental("DRMODEL001")]
internal sealed class SoftSpot
{
    private static readonly FormatKey Middle = new("at", "[x, y, r]", "Its middle.");
    private static readonly FormatKey Size = new(
        "size",
        "[x, y, r]",
        "How far it reaches from its middle each way, in dots; there it still has a third of its strength. A great number takes in all of that way."
    );
    private static readonly FlagKey Both = new(
        "both",
        false,
        "Whether there is one at the same place on the figure's other side too."
    );

    public static readonly FormatKey[] Keys = [Middle, Size, Both];

    private readonly Spot _middle;
    private readonly Spot _size;
    private readonly bool _both;

    public SoftSpot(FileNode node)
    {
        _middle = Shape.ReadSpot(Middle.Need(node));
        FileNode[] size = Size.Need(node).Items(3, 3);
        _size = new Spot(Reach(size[0]), Reach(size[1]), Reach(size[2]));
        _both = Both.Read(node);

        static double Reach(FileNode number) => number.Number(0.1, ReferenceSet.FarthestDot);
    }

    /// <summary>The strength at a place: 1 in the middle.</summary>
    public double At(Spot place) =>
        _both ? Math.Max(HillAt(place, _middle), HillAt(place, _middle with { X = -_middle.X })) : HillAt(place, _middle);

    /// <summary>A soft hill: 1 in its middle, 0.37 at a distance of 1, nothing beyond 2.5.</summary>
    public static double Hill(double squaredDistance) => Math.Exp(-squaredDistance);

    private double HillAt(Spot place, Spot middle)
    {
        Spot off = place - middle;
        (double x, double y, double r) = (off.X / _size.X, off.Y / _size.Y, off.R / _size.R);
        return Hill((x * x) + (y * y) + (r * r));
    }
}
