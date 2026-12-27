using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>The folds the reference views show in a cloth, as shade of one colour.</summary>
[Experimental("DRMODEL001")]
internal sealed class CreasesLayer : PaintLayer
{
    /// <summary>What a view counts falls so quickly with the skin's turning away from it.</summary>
    private const int Falls = 5;

    /// <summary>What the views have to count together to be believed in full; a skin no view looks at has no folds.</summary>
    private const double Believed = 0.05;

    private static readonly FormatKey FoldColour = new(
        "colour",
        "a name out of colours, or \"#RRGGBB\"",
        "The cloth's colour at the bottom of a deep fold: darker than the part's, a little bluer or warmer."
    );
    private static readonly NumberKey Size = new(
        "size",
        2,
        200,
        14,
        "How wide the folds are, in dots: what is darker than its surroundings this far round is a fold. For a figure much smaller or larger than 1300 dots give another."
    );

    public static readonly LayerKind Kind = new(
        new FormatPage(
            "creases",
            "The soft folds of cloth as the reference views show them, as shade in a colour you name; the pictures' own colours are not taken. Only what has the part's colour in the pictures counts, lighter or darker, so a cloth needs its right colour first, and what hides it is no fold. Every view adds what it sees from its side. Its share of the surface is printed as creasedPercent. Painted folds on a smooth skin soon look false: use it for a sash or a sleeve, weakly, and shape the large folds. Where another cloth of nearly the same colour hangs before it, its edge would count as a fold: leave that place out with the keys that say where.",
            [FoldColour, Size, By, .. Strength.PlaceKeys],
            """
            { "name": "sash", "shape": "loft", "colour": "#8070B0", "columns": 32, "rows": { "90": [-15, 15, -12, 11], "112": [-15, 15, -12, 11] },
              "paint": [{ "kind": "creases", "colour": "#4A4078", "size": 5, "by": 0.6 }] }
            """
        )
        {
            Advice =
            [
                "Strengths of 0.3 to 0.6 are enough: folds from a picture on a smooth cloth look like smudges when they are strong.",
            ],
        },
        (node, part) => new CreasesLayer(node, part)
    );

    private readonly Vector3 _colour;
    private readonly double _size;
    private readonly double _by;
    private readonly Strength _strength;

    private CreasesLayer(FileNode node, PaintedPart part)
    {
        _colour = part.ColourOf(FoldColour.Need(node));
        _size = Size.Read(node);
        _by = By.Read(node);
        if (!part.HasPlaces)
            Strength.RefusePlaces(node);
        _strength = new Strength(node);
        part.Pictures.Add(new PictureNeed(null, true, FigureFormat.LayerKindKey.Need(node)));
    }

    public override bool IsCreases => true;

    public override (Vector3 Colour, double Share) At(in PaintPoint point) =>
        throw new InvalidOperationException("the pictures are not opened yet");

    public override PaintLayer For(FigureFile file, in PaintedMesh mesh, ParallelOptions parallel)
    {
        Vector3 cloth = mesh.Colour / 255;
        ReferenceSet references = file.References!;
        ReadOnlyMemory<Vector3> positions = mesh.Positions;
        var folds = new (SeenFrom Seen, FoldMap Map)[references.Views.Count];
        Parallel.For(
            0,
            folds.Length,
            parallel,
            i =>
            {
                ReferenceView view = references.Views[i];
                var seen = new SeenFrom(view.Turn, references);
                (double left, double top, double right, double bottom) = (1e9, 1e9, -1e9, -1e9);
                foreach (Vector3 position in positions.Span)
                {
                    FigurePlace place = references.PlaceOf(position);
                    (double x, double row) = seen.Of(new Spot(place.X, place.Y, place.Row));
                    (left, right) = (Math.Min(left, x), Math.Max(right, x));
                    (top, bottom) = (Math.Min(top, row), Math.Max(bottom, row));
                }

                folds[i] = (
                    seen,
                    new FoldMap(
                        view,
                        cloth,
                        _size,
                        (left + view.Centre, top, right + view.Centre, bottom),
                        parallel.CancellationToken
                    )
                );
            }
        );
        return new Laid(this, folds, new OwnSkin(file, mesh));
    }

    /// <summary>The layer with the folds of the views.</summary>
    private sealed class Laid(CreasesLayer layer, (SeenFrom Seen, FoldMap Map)[] folds, OwnSkin skin) : PaintLayer
    {
        public override bool IsCreases => true;

        public override (Vector3 Colour, double Share) At(in PaintPoint point)
        {
            double strength = layer._strength.At(point.Place, point.Along, point.Across);
            if (strength <= 0 || !IsInAFold(point))
                return default;
            (double sum, double all) = (0, Believed);
            foreach ((SeenFrom seen, FoldMap map) in folds)
            {
                double facing = Spot.Dot(point.Facing, seen.Way);
                // The inside of a sleeve's back faces the viewer too, but what is seen there is the front.
                if (facing <= 0 || skin.Hides(point.OnFigure, seen.WayFrom(point.OnFigure)))
                    continue;
                double weight = Math.Pow(facing, Falls);
                sum += weight * FoldAt(point, seen, map);
                all += weight;
            }

            return (layer._colour, layer._by * strength * sum / all);
        }

        /// <summary>Whether a view shows a fold there, of this skin or of what hides it: most places have none, and that is quickly said.</summary>
        private bool IsInAFold(in PaintPoint point)
        {
            foreach ((SeenFrom seen, FoldMap map) in folds)
                if (Spot.Dot(point.Facing, seen.Way) > 0 && FoldAt(point, seen, map) > 0)
                    return true;
            return false;
        }

        private static double FoldAt(in PaintPoint point, SeenFrom seen, FoldMap map)
        {
            (double x, double row) = seen.Of(point.OnFigure);
            return map.At(x, row);
        }
    }
}
