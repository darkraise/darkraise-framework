using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>Colours typed one by one.</summary>
[Experimental("DRMODEL001")]
internal sealed class TableLayer : PaintLayer
{
    private const int MostColours = 4096;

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

    private readonly double[] _along;

    /// <summary>Red, green and blue times their share, and the share.</summary>
    private readonly Vector4[][] _lines;
    private readonly double _by;

    private TableLayer(FileNode node, PaintedPart part)
    {
        if (!part.HasPlaces)
            throw FigureFormat.LayerKindKey.Need(node).Refuse("a melt has no table: " + Strength.NoPlaces);
        FileNode table = Colours.Need(node);
        var lines = new SortedList<double, Vector4[]>();
        foreach ((string key, FileNode value) in Shape.ReadTable(table))
        {
            double along = value.KeyNumber(key, "a share of the length", 0, 1);
            Vector4[] line =
            [
                .. value.Items(MostColours, 1).Select(item => item.IsNull ? Vector4.Zero : new Vector4(part.ColourOf(item), 1)),
            ];
            if (!lines.TryAdd(along, line))
                throw value.Refuse("this place is given twice");
        }

        if (lines.Count == 0)
            throw table.Refuse("at least one line is needed");
        _along = [.. lines.Keys];
        _lines = [.. lines.Values];
        _by = By.Read(node);
    }

    public override bool IsCopied => true;

    public override (Vector3 Colour, double Share) At(in PaintPoint point)
    {
        int next = Array.BinarySearch(_along, point.Along);
        next = next < 0 ? ~next : next;
        Vector4 mixed;
        if (next == 0 || next == _along.Length)
        {
            mixed = Across(_lines[Math.Min(next, _along.Length - 1)], point.Across);
        }
        else
        {
            double share = (point.Along - _along[next - 1]) / (_along[next] - _along[next - 1]);
            mixed = Mix(Across(_lines[next - 1], point.Across), Across(_lines[next], point.Across), share);
        }

        return mixed.W > 0 ? (new Vector3(mixed.X, mixed.Y, mixed.Z) / mixed.W, _by * mixed.W) : (default, 0);
    }

    private static Vector4 Across(Vector4[] line, double across)
    {
        double at = Math.Clamp(across, 0, 1) * (line.Length - 1);
        int before = Math.Min((int)at, Math.Max(0, line.Length - 2));
        return line.Length == 1 ? line[0] : Mix(line[before], line[before + 1], at - before);
    }

    private static Vector4 Mix(Vector4 a, Vector4 b, double share) => (a * (float)(1 - share)) + (b * (float)share);
}
