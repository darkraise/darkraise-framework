using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Painting;

/// <summary>The skin of a part as what stands in the way: a viewer does not see the places that lie behind it.</summary>
[Experimental("DRMODEL001")]
internal sealed class OwnSkin(FigureFile file, in PaintedMesh mesh)
{
    /// <summary>How far before a place it is looked whether something hides it, in dots.</summary>
    private const double OffTheSkin = 1;

    private readonly MeshSurfaceIndex _skin = mesh.Surface.Value;
    private readonly double _metresPerDot = file.MetresPerDot;
    private readonly double _groundRow = file.GroundRow;

    /// <summary>Whether something of the part stands between a place of it and the viewer.</summary>
    /// <param name="place">Where it really lies on the figure.</param>
    /// <param name="way">The way from there to the viewer.</param>
    public bool Hides(Spot place, Spot way) =>
        _skin.Raycast(InMesh(place + (way * OffTheSkin)), new Vector3((float)way.X, (float)-way.R, (float)-way.Y)) is not null;

    /// <summary>The place of the skin nearest to one beside it.</summary>
    public Spot Nearest(Spot place)
    {
        if (_skin.Closest(InMesh(place)) is not SurfaceHit hit)
            return place;
        FigurePlace found = FigurePlace.Of(hit.Position, _metresPerDot, _groundRow);
        return new Spot(found.X, found.Y, found.Row);
    }

    private Vector3 InMesh(Spot place) =>
        new Vector3((float)place.X, (float)(_groundRow - place.R), (float)-place.Y) * (float)_metresPerDot;
}
