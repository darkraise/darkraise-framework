using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>One layer of a part's paint, read and checked: a colour for every place of the skin, and how much of it.</summary>
[Experimental("DRMODEL001")]
internal abstract class PaintLayer
{
    /// <summary>The key of the colour, which more than one kind has.</summary>
    protected static readonly FormatKey Colour = new("colour", "a name out of colours, or \"#RRGGBB\"", "Its colour.");

    /// <summary>The key that says how much of a layer is seen.</summary>
    protected static readonly NumberKey By = new(
        "by",
        0,
        1,
        1,
        "How much of it is seen where it is strongest: at 1 nothing shows through."
    );

    /// <summary>Whether it is copied from somewhere instead of said, which a figure may have little of.</summary>
    public virtual bool IsCopied => false;

    /// <summary>Whether it shades the folds that pictures show, whose share of the figure is told.</summary>
    public virtual bool IsCreases => false;

    /// <summary>A skin that faces the viewer less than this gets nothing of what is seen from there, and one that does more than the second all of it.</summary>
    private const double Edgewise = 0.05;
    private const double Open = 0.3;

    /// <summary>How much a skin gets of what is laid on from a viewer's side, from 0 to 1.</summary>
    /// <param name="facing">Where the skin faces.</param>
    /// <param name="way">The way to the viewer.</param>
    protected static double OpenTo(Spot facing, Spot way) => Soft((Spot.Dot(facing, way) - Edgewise) / (Open - Edgewise));

    /// <summary>Grows softly from 0 to 1 while the share does; before and behind it stays.</summary>
    protected static float Soft(double share)
    {
        double at = Math.Clamp(share, 0, 1);
        return (float)(at * at * (3 - (2 * at)));
    }

    /// <summary>The colour at a place, red, green and blue from 0 to 1 as a file types them, and its share there, from 0 to 1.</summary>
    public abstract (Vector3 Colour, double Share) At(in PaintPoint point);

    /// <summary>The layer ready to paint a part, with what it needs of the pictures; itself when it needs nothing.</summary>
    /// <param name="file">The file of the figure, with its pictures.</param>
    /// <param name="mesh">The part.</param>
    /// <param name="parallel">Stops the work, and on how many threads it is done.</param>
    public virtual PaintLayer For(FigureFile file, in PaintedMesh mesh, ParallelOptions parallel) => this;
}

/// <summary>A place on the skin of a part that gets its colour.</summary>
/// <param name="Place">Where it lies on the figure; for the part a mirror made, on the side of the part it was made of.</param>
/// <param name="Along">How far down its shape it lies, from 0 to 1.</param>
/// <param name="Across">How far through its row it lies, from 0 to 1.</param>
/// <param name="Facing">Where the skin really faces there.</param>
/// <param name="IsMirrored">Whether a mirror made the part, so that it lies on the other side than <paramref name="Place"/>.</param>
/// <param name="Side">The side of the small square that gets this colour, in dots.</param>
[Experimental("DRMODEL001")]
internal readonly record struct PaintPoint(Spot Place, double Along, double Across, Spot Facing, bool IsMirrored, double Side)
{
    /// <summary>Where it really lies on the figure.</summary>
    public Spot OnFigure => IsMirrored ? Place.Turned() : Place;
}

/// <summary>A kind of layer: its page and how it is read.</summary>
[Experimental("DRMODEL001")]
internal sealed record LayerKind(FormatPage Page, Func<FileNode, PaintedPart, PaintLayer> Read);

/// <summary>What a layer has to know of its part to be read.</summary>
/// <param name="Name">The part's name.</param>
/// <param name="ColourOf">Reads a colour, a name or its number: red, green and blue from 0 to 1.</param>
/// <param name="HasPlaces">Whether along and across mean something on it: on a melt they begin anew at each of its pieces.</param>
/// <param name="Pictures">Takes the pictures the layer needs; they are opened when all parts are read.</param>
[Experimental("DRMODEL001")]
internal sealed record PaintedPart(
    string Name,
    Func<FileNode, Vector3> ColourOf,
    bool HasPlaces,
    ICollection<PictureNeed> Pictures
);

/// <summary>What a part says of its paint, besides its colour.</summary>
/// <param name="Layers">The layers, one over the other.</param>
/// <param name="Detail">How many times its usual length it gets on the sheet.</param>
/// <param name="Shade">Its corner shade, or null when it has that of the figure.</param>
/// <param name="Numbers">The numbers typed for it.</param>
[Experimental("DRMODEL001")]
internal sealed record PartPaint(IReadOnlyList<PaintLayer> Layers, double Detail, ShadeSpec? Shade, int Numbers);
