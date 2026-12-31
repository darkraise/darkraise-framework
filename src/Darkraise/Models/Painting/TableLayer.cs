using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>Colours typed one by one.</summary>
[Experimental("DRMODEL001")]
internal sealed class TableLayer : PaintLayer
{
    private static readonly FormatKey Colours = new(
        "colours",
        """{ "<share>": ["#RRGGBB", null, …], … }""",
        "Lines of colours, each at its place along the shape, from 0 to 1. The colours of a line stand at even steps across, the first at 0 and the last at 1, so on a shape that goes round give the first again as the last; one colour alone fills its line. null leaves what stands before the layer. In between they are mixed, and the first and the last line hold beyond them."
    );

    public static readonly LayerKind Kind = new(
        new FormatPage(
            "table",
            "Raw colours over the length and the width of a shape, for a pattern no other layer can say. It counts as copied paint, of which --strict allows little. Not for a melt.",
            [Colours, By],
            """
            { "name": "sock", "shape": "tube", "colour": "#F0F0F0", "columns": 16, "path": [[10, 0, 150, 7], [10, 0, 190, 6]],
              "paint": [{ "kind": "table", "by": 0.9, "colours": {
                "0.2": [null], "0.21": ["#C04040", "#4060C0", "#C04040", "#4060C0", "#C04040"],
                "0.4": ["#C04040", "#4060C0", "#C04040", "#4060C0", "#C04040"], "0.41": [null] } }] }
            """
        ),
        (node, part) => new TableLayer(node, part)
    );

    /// <summary>Red, green and blue times their share, and the share.</summary>
    private readonly PlaceTable _colours;
    private readonly double _by;

    private TableLayer(FileNode node, PaintedPart part)
    {
        if (!part.HasPlaces)
            throw FigureFormat
                .LayerKindKey.Need(node)
                .Refuse($"a melt has no table: {Strength.NoPlaces}; use 'ramp', 'spot' or 'line' instead");
        _colours = new PlaceTable(Colours.Need(node), item => item.IsNull ? Vector4.Zero : new Vector4(part.ColourOf(item), 1));
        _by = By.Read(node);
    }

    public override bool IsCopied => true;

    public override (Vector3 Colour, double Share) At(in PaintPoint point)
    {
        Vector4 mixed = _colours.At(point.Along, point.Across);
        return mixed.W > 0 ? (new Vector3(mixed.X, mixed.Y, mixed.Z) / mixed.W, _by * mixed.W) : (default, 0);
    }
}
