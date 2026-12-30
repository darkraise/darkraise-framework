using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>A soft spot of a colour.</summary>
[Experimental("DRMODEL001")]
internal sealed class SpotLayer : PaintLayer
{
    public static readonly LayerKind Kind = new(
        new FormatPage(
            "spot",
            "A soft spot of a colour round one place: cheeks, knees, ears, finger tips. It takes in every skin of the part near it, so give a small size into the depth when what lies behind is not meant.",
            [Colour, .. SoftSpot.Keys, By],
            """
            { "name": "head", "shape": "loft", "colour": "#E8C09A", "steps": 14,
              "rows": { "20": [-3, 3, -3, 3], "28": [-15, 15, -15, 15], "44": [-20, 20, -19, 20], "60": [-13, 13, -15, 13], "70": [-6, 6, -6, 7] },
              "paint": [{ "kind": "spot", "colour": "#E08070", "at": [9, -14, 53], "size": [5, 6, 3.5], "by": 0.4, "both": true }] }
            """
        ),
        (node, part) => new SpotLayer(node, part)
    );

    private readonly Vector3 _colour;
    private readonly SoftSpot _spot;
    private readonly double _by;

    private SpotLayer(FileNode node, PaintedPart part)
    {
        _colour = part.ColourOf(Colour.Need(node));
        _spot = new SoftSpot(node);
        _by = By.Read(node);
    }

    public override (Vector3 Colour, double Share) At(in PaintPoint point) => (_colour, _by * _spot.At(point.Place));
}
