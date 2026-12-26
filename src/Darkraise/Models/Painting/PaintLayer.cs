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

    /// <summary>The colour at a place, red, green and blue from 0 to 1 as a file types them, and its share there, from 0 to 1.</summary>
    public abstract (Vector3 Colour, double Share) At(in PaintPoint point);
}

/// <summary>A place on the skin of a part that gets its colour.</summary>
/// <param name="Place">Where it lies on the figure; for the part a mirror made, on the side of the part it was made of.</param>
/// <param name="Along">How far down its shape it lies, from 0 to 1.</param>
/// <param name="Across">How far through its row it lies, from 0 to 1.</param>
[Experimental("DRMODEL001")]
internal readonly record struct PaintPoint(Spot Place, double Along, double Across);

/// <summary>A kind of layer: its page and how it is read.</summary>
[Experimental("DRMODEL001")]
internal sealed record LayerKind(FormatPage Page, Func<FileNode, PaintedPart, PaintLayer> Read);

/// <summary>What a layer has to know of its part to be read.</summary>
/// <param name="Name">The part's name.</param>
/// <param name="ColourOf">Reads a colour, a name or its number: red, green and blue from 0 to 1.</param>
/// <param name="HasPlaces">Whether along and across mean something on it: on a melt they begin anew at each of its pieces.</param>
[Experimental("DRMODEL001")]
internal sealed record PaintedPart(string Name, Func<FileNode, Vector3> ColourOf, bool HasPlaces);

/// <summary>What a part says of its paint, besides its colour.</summary>
/// <param name="Layers">The layers, one over the other.</param>
/// <param name="Detail">How many times its usual length it gets on the sheet.</param>
/// <param name="Shade">Its corner shade, or null when it has that of the figure.</param>
/// <param name="Numbers">The numbers typed for it.</param>
[Experimental("DRMODEL001")]
internal sealed record PartPaint(IReadOnlyList<PaintLayer> Layers, double Detail, ShadeSpec? Shade, int Numbers);
