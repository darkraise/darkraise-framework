using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>A colour that comes and goes softly.</summary>
[Experimental("DRMODEL001")]
internal sealed class RampLayer : PaintLayer
{
    public static readonly LayerKind Kind = new(
        new FormatPage(
            "ramp",
            "A colour that grows over what stands before it: towards the tips of hair, the hem of a skirt, the inside of a sleeve, or a stripe where a table goes up and down again. Without a key that says where, it grows from nothing at the shape's beginning to full at its end; a melt needs rows or between.",
            [Colour, By, .. Strength.PlaceKeys],
            """
            { "name": "skirt", "shape": "loft", "colour": "#5A78B8", "lids": false, "columns": 32, "steps": 6,
              "rows": { "118": [-17, 17, -13, 14], "160": [-46, 46, -40, 44] },
              "paint": [{ "kind": "ramp", "colour": "#2C3E70", "by": 0.6 },
                        { "kind": "ramp", "colour": "#F0F0F0", "along": { "0.86": 0, "0.87": 1, "0.92": 1, "0.93": 0 } },
                        { "kind": "ramp", "colour": "#203060", "by": 0.4, "between": [[0, -10, 118], [0, 44, 118]] }],
              "modifiers": [{ "kind": "thickness", "by": 1 }] }
            """
        )
        {
            Advice =
            [
                "The rims of a sash or a belt are two narrow stripes: a table by along that goes up and down again at each edge.",
            ],
        },
        (node, part) => new RampLayer(node, part)
    );

    private readonly Vector3 _colour;
    private readonly double _by;
    private readonly Strength _strength;

    private RampLayer(FileNode node, PaintedPart part)
    {
        _colour = part.ColourOf(Colour.Need(node));
        _by = By.Read(node);
        if (!part.HasPlaces)
            Strength.RefusePlaces(node);
        bool saysWhere = Strength.PlaceKeys.Any(key => key.Find(node) is not null);
        if (!saysWhere && !part.HasPlaces)
            throw node.Refuse("on a melt it needs 'rows' or 'between' to say where");
        _strength = new Strength(node, grows: !saysWhere);
    }

    public override (Vector3 Colour, double Share) At(in PaintPoint point) =>
        (_colour, _by * _strength.At(point.Place, point.Along, point.Across));
}
