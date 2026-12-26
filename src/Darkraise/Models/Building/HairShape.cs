using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>Hair as one closed skin: locks from a parting over a hull down to a hem.</summary>
[Experimental("DRMODEL001")]
internal sealed class HairShape : Shape
{
    private const int MostLocks = 500;

    /// <summary>The share of the rows above the crown.</summary>
    private const double CapShare = 0.4;

    private static readonly FormatKey Over = new(
        "over",
        "a part's name",
        "The hull: a loft earlier in the file whose rows say how far the hair reaches, read off its outline in the pictures. Give that part \"guide\": true, so that it is left out of the figure. Its modifiers do not count."
    );
    private static readonly FormatKey Parting = new("parting", "[x, y]", "Where on top of the hull the locks begin.");
    private static readonly FormatKey Hem = new(
        "hem",
        "a row, or { \"<degrees>\": row, … }",
        "How far down the hair goes, by angle; a table up to 180 degrees counts for both sides. High in front, where single locks fall over the forehead."
    );
    private static readonly CountKey Locks = new("locks", 3, MostLocks, "20", "The locks side by side round the head.");
    private static readonly NumberKey Bulge = new(
        "bulge",
        0,
        1000,
        4,
        "How deep the grooves between the locks go in; the locks themselves reach the hull."
    );
    private static readonly NumberKey Tips = new(
        "tips",
        0,
        1000,
        8,
        "How far a lock's middle hangs below its edges at the hem, which makes it end in a point."
    );
    private static readonly NumberKey Uneven = new(
        "uneven",
        0,
        1,
        0.5,
        "How much the locks differ in width and length; 0 makes all alike."
    );
    private static readonly NumberKey Tuck = new(
        "tuck",
        -1000,
        1000,
        4,
        "How far the hem turns in towards the head; below 0 it turns out."
    );
    private static readonly FormatKey Crown = new(
        "crown",
        "a row; a fifth of the way down the hull when missing",
        "The row where the locks leave the top of the head and begin to hang."
    );
    private static readonly CountKey Columns = new("columns", 3, 100, "6", "The points across each lock.");
    private static readonly CountKey Steps = new("steps", 4, MostSteps, "17", "The rows of faces from the parting to the hem.");

    public static readonly ShapeKind Kind = new(
        new FormatPage(
            "hair",
            "Hair as one closed skin: locks side by side that run from a parting over a hull down to a hem. Lay single locks on it as tubes, for a fringe and whatever stands off.",
            [Over, Parting, Hem, Locks, Bulge, Tips, Uneven, Tuck, Crown, Columns, Steps, Dice.Seed],
            """
            { "name": "hair hull", "shape": "loft", "guide": true,
              "rows": { "17": [-3, 3, -1, 5], "22": [-13, 13, -13, 15], "36": [-22, 22, -22, 24], "60": [-23, 23, -20, 25], "76": [-20, 20, -12, 22] } },
            { "name": "hair", "shape": "hair", "over": "hair hull", "parting": [-4, -3], "locks": 14, "bulge": 2, "tips": 4,
              "hem": { "0": 33, "50": 40, "75": 70, "180": 74 } },
            { "name": "lock", "shape": "tube", "on": "hair", "from": "front", "above": [-3, 0, 0.5, 1],
              "path": [[-4, 0, 20, 3, 1.5], [2, 0, 27, 4, 2], [7, 0, 38, 3.5, 2], [6, 0, 46, 0.3]] }
            """
        ),
        node => new HairShape(node)
    );

    private readonly PartRef _over;
    private readonly FileNode _node;
    private readonly (double X, double Y) _parting;
    private readonly LoftShape.AngleTable _hem;
    private readonly int _locks;
    private readonly double _bulge;
    private readonly double _tips;
    private readonly double _uneven;
    private readonly double _tuck;
    private readonly double? _crown;
    private readonly int _columns;
    private readonly int _steps;
    private readonly int _seed;

    private HairShape(FileNode node)
    {
        _node = node;
        FileNode over = Over.Need(node);
        _over = new PartRef(over, over.String(), IsLoft: true);
        FileNode[] parting = Parting.Need(node).Items(2, 2);
        _parting = (parting[0].Number(-Far, Far), parting[1].Number(-Far, Far));
        _hem = new LoftShape.AngleTable(Hem.Need(node));
        _locks = Locks.Read(node) ?? 20;
        _bulge = Bulge.Read(node);
        _tips = Tips.Read(node);
        _uneven = Uneven.Read(node);
        _tuck = Tuck.Read(node);
        _crown = Crown.Find(node)?.Number(-Far, Far);
        _columns = Columns.Read(node) ?? 6;
        _steps = Steps.Read(node) ?? 17;
        _seed = Dice.Seed.Read(node) ?? 1;
    }

    // Two more rows close it inside its hem.
    public override long Points => Surface.CountOf(_steps + 2, RowPoints, lids: true);

    public override bool IsClosed => true;

    public override int RowPoints => _locks * _columns;

    public override IReadOnlyList<PartRef> Needs => [_over];

    public override Surface Make(Others others, CancellationToken cancellationToken)
    {
        var hull = (LoftShape)others.ShapeOf(_over);
        double crown = _crown ?? (hull.First + ((hull.Last - hull.First) / 5));
        if (crown <= hull.First || crown >= hull.Last)
            throw _node.Refuse(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the crown has to lie between the hull's first and last row, {hull.First} and {hull.Last}"
                )
            );
        Spot middle = hull.MiddleAt(crown);
        if (!hull.Holds(_parting.X, _parting.Y, crown))
            throw _node.Refuse("the parting lies outside the hull at the crown's row");

        int count = RowPoints;
        double[] angles = new double[count];
        double[] grooves = new double[count];
        double[] hems = new double[count];
        ReadLocks(angles, grooves, hems, crown + 1);

        int cap = Math.Max(2, (int)Math.Round(_steps * CapShare));
        var places = new List<Spot>(count * (_steps + 2));
        double[] rowGrooves = new double[count];
        for (int row = 1; row <= cap; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double share = (double)row / cap;
            double out_ = share * (0.65 + (0.35 * share));
            for (int j = 0; j < count; j++)
            {
                Spot ring = hull.OvalAt(crown, crown, angles[j]);
                double x = _parting.X + ((ring.X - _parting.X) * out_);
                double y = _parting.Y + ((ring.Y - _parting.Y) * out_);
                Spot place = row == cap ? ring : new Spot(x, y, hull.TopAt(x, y, crown));
                Spot off = place with { R = 0 } - middle with { R = 0 };
                double far = Math.Min(1, off.Length / Math.Max(1e-6, (ring with { R = 0 } - middle with { R = 0 }).Length));
                rowGrooves[j] = grooves[j] * Math.Min(1, 1.5 * share);
                places.Add(place + (off.Unit() * (rowGrooves[j] * far)) + new Spot(0, 0, -rowGrooves[j] * (1 - far)));
            }
        }

        int hang = _steps - cap;
        for (int row = 1; row <= hang; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double share = Math.Pow((double)row / hang, 1.2);
            double tucked = _tuck * Math.Pow(Math.Clamp((share - 0.6) / 0.4, 0, 1), 2);
            for (int j = 0; j < count; j++)
            {
                double at = crown + ((hems[j] - crown) * share);
                Spot place = hull.OvalAt(at, at, angles[j]);
                Spot outward = (place with { R = 0 } - hull.MiddleAt(at) with { R = 0 }).Unit();
                places.Add(place + (outward * (grooves[j] - tucked)));
            }
        }

        // Two rings further in and up close the skin where it is not seen.
        Spot[] hemRow = [.. places.TakeLast(count)];
        foreach ((double size, double up) in ((double, double)[])[(0.88, 0.03), (0.6, 0.12)])
            for (int j = 0; j < count; j++)
            {
                Spot place = hemRow[j];
                Spot centre = hull.MiddleAt(place.R);
                places.Add(
                    new Spot(
                        centre.X + ((place.X - centre.X) * size),
                        centre.Y + ((place.Y - centre.Y) * size),
                        place.R - (up * (place.R - crown))
                    )
                );
            }

        return Surface.OfGrid([.. places], count, isRing: true, lids: true, null, null, cancellationToken);
    }

    /// <summary>The angle, the depth in its groove (0 on the hull, below 0 inside) and the hem's row of each point of a row.</summary>
    private void ReadLocks(double[] angles, double[] grooves, double[] hems, double highest)
    {
        var dice = new Dice(_seed);
        double[] edges = [.. dice.Next(_locks).Select((number, i) => (i + 0.35 + (number * 0.4 * _uneven)) * 360 / _locks)];
        double[] longer = [.. dice.Next(_locks).Select(number => number * 2 * _uneven * _tips)];
        for (int j = 0; j < angles.Length; j++)
        {
            int k = j / _columns;
            double share = (double)(j % _columns) / _columns;
            double next = k + 1 < _locks ? edges[k + 1] : edges[0] + 360;
            angles[j] = edges[k] + ((next - edges[k]) * share);
            grooves[j] = _bulge * (Math.Pow(Math.Sin(Math.PI * share), 0.55) - 1);
            double off = Math.Abs((2 * share) - 1);
            // Two neighbours meet in one groove, which hangs as long as both of them do on the mean.
            double length = double.Lerp(longer[k], longer[(k + (share < 0.5 ? _locks - 1 : 1)) % _locks], off / 2);
            hems[j] = Math.Max(highest, _hem.At(angles[j]) + length - (_tips * Math.Pow(off, 1.5)));
        }
    }
}
