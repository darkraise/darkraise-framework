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

    /// <summary>How deep the inner skin of an arc lies under the bottom of its grooves.</summary>
    private const double Wall = 2;

    private static readonly FormatKey Over = new(
        "over",
        "a part's name",
        "The hull: a loft earlier in the file whose rows say how far the hair reaches, read off its outline in the pictures. Give that part \"guide\": true, so that it is left out of the figure. Its modifiers do not count."
    );
    private static readonly FormatKey Parting = new("parting", "[x, y]", "Where on top of the hull the locks begin.");
    private static readonly FormatKey Hem = new(
        "hem",
        "a row, or { \"<degrees>\": row, … }",
        "How far down the hair goes, by angle; a table up to 180 degrees counts for both sides. High in front, where a fringe or single locks fall over the forehead."
    );
    private static readonly FormatKey Flow = new(
        "flow",
        "degrees, or { \"<degrees>\": degrees, … }",
        "How far a lock has gone round the head by the time it reaches the hem, from -360 to 360: towards greater angles, below 0 the other way. In a table each lock takes the number of the angle where it leaves the crown; a table up to 180 degrees counts for both sides and turns them opposite ways, as in a mirror, so locks that sweep towards the back need 0 at 180 and those that sweep towards the front 0 at 0, or the two sides cross there, while one number turns all the same way. What ends higher turns sooner, so a steep hem, or long tips on short uneven locks, can make neighbours cross as well. Locks that would cross are refused. hem counts where the lock ends. With tips a lock's edges end higher and so earlier on this way, which bends its tip like a hook. 0 when missing: straight down."
    );
    private static readonly FormatKey Arc = new(
        "arc",
        "[from, to] in degrees",
        "Hair over this piece of the round alone, as in arc of a loft: [-70, 80] is a fringe. hem and flow keep their angles from 0 to 360 there, so -70 is 290 in them. It gets an inner skin of its own and runs out thin at its edges, so it can lie over other hair."
    );
    private static readonly CountKey Locks = new(
        "locks",
        3,
        MostLocks,
        "20",
        "The locks side by side, round the head or through arc."
    );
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
    private static readonly FormatKey Lean = new(
        "lean",
        "a number, or { \"<degrees>\": number, … }",
        "Where across a lock its tip hangs, from -1 to 1: 0 in the middle, which is so when missing; towards 1 at the edge with the greater angle, towards -1 at the other. That side ends steeply and the other runs up in one long line, so the tips look like sickles and not like the teeth of a comb. Give it the sign of flow. A table is read like that of flow, at the angle where the lock's middle leaves the crown."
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
            "Hair as one closed skin: locks side by side that run from a parting over a hull down to a hem, and sweep round the head with flow. A second one with arc, over a hull that lies a little further out in front, is a fringe. Lay single locks on them as tubes for whatever stands off.",
            [Over, Parting, Hem, Flow, Arc, Locks, Bulge, Tips, Lean, Uneven, Tuck, Crown, Columns, Steps, Dice.Seed],
            """
            { "name": "hair hull", "shape": "loft", "guide": true,
              "rows": { "17": [-3, 3, -1, 5], "22": [-13, 13, -13, 15], "36": [-22, 22, -22, 24], "60": [-23, 23, -20, 25], "76": [-20, 20, -12, 22] } },
            { "name": "hair", "shape": "hair", "colour": "#4A3428", "over": "hair hull", "parting": [-4, -3], "locks": 14, "bulge": 1.5, "tips": 4,
              "hem": { "0": 33, "50": 40, "75": 70, "180": 74 }, "flow": { "0": 0, "110": 10, "180": 25, "250": 10 }, "rough": 0.75,
              "paint": [{ "kind": "strands", "dark": "#2E1E16", "light": "#6A4C3A", "count": 40, "by": 0.7 }] },
            { "name": "fringe hull", "shape": "loft", "guide": true,
              "rows": { "16": [-3, 3, -2, 5], "22": [-14, 14, -14.5, 15], "36": [-23.5, 23.5, -24, 24], "60": [-24.5, 24.5, -23, 25] } },
            { "name": "fringe", "shape": "hair", "colour": "#4A3428", "over": "fringe hull", "parting": [-4, -3], "arc": [-75, 70],
              "locks": 8, "bulge": 1, "tips": 6, "tuck": 1, "rough": 0.75,
              "hem": { "0": 42, "30": 44, "60": 52, "290": 50, "330": 44 },
              "flow": { "0": 18, "70": 10, "300": -6, "335": -8, "345": 14 }, "lean": { "25": 0.9, "290": -0.8, "330": -0.9, "350": 0.8 },
              "paint": [{ "kind": "strands", "dark": "#2E1E16", "light": "#6A4C3A", "count": 24, "by": 0.7 },
                        { "kind": "strands", "light": "#A88068", "count": 30, "seed": 2, "rows": { "24": 0, "27": 1, "31": 1, "35": 0 }, "ragged": 1 }] },
            { "name": "lock", "shape": "tube", "colour": "#4A3428", "on": "hair", "from": "left", "above": [-1.5, 0, 0.5, 1],
              "path": [[0, 2, 24, 1, 0.6], [0, 5, 36, 2.2, 1.2], [0, 6, 48, 2, 1.2], [0, 4, 60, 0.2]] }
            """
        )
        {
            Advice =
            [
                "Make a head of hair of two or three of these: one all round, its hem high in front, over it a fringe with arc and a hull of its own, and beside the face, where the pictures show it, another with a few locks. Such pieces lying over each other look like locks. Tubes laid across the hair leave dark seams: keep them for single strands that stand off.",
                "The hull of a piece on top lies further out than the hull below it, by a dot more than the piece's bulge, or the hair below comes through its grooves in dotted lines. At the crown the two lie close together, or a dark step runs round the piece like a hairband.",
                "The head stays a few dots inside the bottom of the grooves, which is the hull less bulge, or skin shows in them. Tips sink into the cheek where the hull at their row is not wider than the head and tuck together.",
                "For a swept fringe give flow, lean with the same sign, tips of one or two hundredths of the figure's height, and a hem that rises or falls from lock to lock. An even hem with tips in the middle looks like the teeth of a comb. Give columns an even number, or no lock has a point in its middle for the tip.",
                "Hair beside the face begins behind the corner of the eye and ends before the ear. One whose arc begins far back and whose flow brings it forward leaves the ear free.",
                "Hair looks like plastic with much gloss: rough well above its usual number, strands of light and dark over all of it, and the sheen as a second layer of light strands alone, within rows and with ragged at 1. Its corner shade is weak, the tight one a third or less.",
            ],
        },
        node => new HairShape(node)
    );

    private readonly PartRef _over;
    private readonly FileNode _node;
    private readonly FileNode? _flow;
    private readonly (double X, double Y) _parting;
    private readonly LoftShape.AngleTable _hem;
    private readonly (double From, double To)? _arc;
    private readonly int _locks;
    private readonly double _bulge;
    private readonly double _tips;
    private readonly double _uneven;
    private readonly double _tuck;
    private readonly double? _crown;
    private readonly int _columns;
    private readonly int _steps;

    /// <summary>The points of one skin's row.</summary>
    private readonly Strand[] _strands;

    private HairShape(FileNode node)
    {
        _node = node;
        FileNode over = Over.Need(node);
        _over = new PartRef(over, over.String(), IsLoft: true);
        FileNode[] parting = Parting.Need(node).Items(2, 2);
        _parting = (parting[0].Number(-Far, Far), parting[1].Number(-Far, Far));
        _hem = new LoftShape.AngleTable(Hem.Need(node));
        _arc = LoftShape.ReadArc(Arc, node);
        _locks = Locks.Read(node) ?? 20;
        _bulge = Bulge.Read(node);
        _tips = Tips.Read(node);
        _uneven = Uneven.Read(node);
        _tuck = Tuck.Read(node);
        _crown = Crown.Find(node)?.Number(-Far, Far);
        _columns = Columns.Read(node) ?? 6;
        _steps = Steps.Read(node) ?? 17;
        _flow = Flow.Find(node);
        _strands = ReadStrands(new Dice(Dice.Seed.Read(node) ?? 1));
    }

    // All round, two more rows close it inside its hem; an arc has a second skin that shares the points of its edges.
    public override long Points =>
        _arc is null
            ? Surface.CountOf(_steps + 2, _strands.Length, lids: true)
            : 1 + ((long)_steps * _strands.Length) + ((_steps - 1L) * (_strands.Length - 2));

    public override bool IsClosed => true;

    public override int RowPoints => _arc is null ? _strands.Length : 0;

    public override IReadOnlyList<PartRef> Needs => [_over];

    private int CapRows => Math.Max(2, (int)Math.Round(_steps * CapShare));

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
        if (!hull.Holds(_parting.X, _parting.Y, crown))
            throw _node.Refuse("the parting lies outside the hull at the crown's row");
        RefuseCrossings(crown, cancellationToken);

        var places = new List<Spot>((int)Points);
        for (int row = 0; row < _steps; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (Strand strand in _strands)
                places.Add(PlaceOf(hull, crown, row, strand, wall: 0));
        }

        return _arc is null
            ? CloseRing(places, hull, crown, cancellationToken)
            : CloseArc(places, hull, crown, cancellationToken);
    }

    /// <summary>The place of a strand in a row, <paramref name="wall"/> dots under the outer skin.</summary>
    private Spot PlaceOf(LoftShape hull, double crown, int row, Strand strand, double wall)
    {
        int cap = CapRows;
        if (row < cap)
        {
            double share = (row + 1.0) / cap;
            double out_ = share * (0.65 + (0.35 * share));
            Spot ring = hull.OvalAt(crown, crown, strand.Angle);
            double x = _parting.X + ((ring.X - _parting.X) * out_);
            double y = _parting.Y + ((ring.Y - _parting.Y) * out_);
            Spot place = row + 1 == cap ? ring : new Spot(x, y, hull.TopAt(x, y, crown));
            Spot middle = hull.MiddleAt(crown);
            Spot off = place with { R = 0 } - middle with { R = 0 };
            double far = Math.Min(1, off.Length / Math.Max(1e-6, (ring with { R = 0 } - middle with { R = 0 }).Length));
            // All grooves meet at the parting: they begin there at nothing, or they would make a knot.
            double depth = (strand.Groove * Math.Pow((double)row / (cap - 1), 1.5)) - wall;
            return place + (off.Unit() * (depth * far)) + new Spot(0, 0, -depth * (1 - far));
        }

        double way = (row + 1.0 - cap) / (_steps - cap);
        double down = Math.Pow(way, 1.2);
        double tucked = _tuck * Math.Pow(Math.Clamp((down - 0.6) / 0.4, 0, 1), 2);
        // It leaves the crown straight down and goes on evenly from about half the way. The strands of a lock go side by
        // side, so one that ends above the lock's tip has not come round as far: that bends the tip like a hook.
        double most = WayOf(strand.Hem, crown);
        double gone = way * Math.Pow(most / WayOf(strand.Tip, crown), 1 / 1.2);
        double turned = Turned(strand, gone);
        double at = crown + (most * down);
        Spot on = hull.OvalAt(at, at, strand.Angle + turned);
        Spot outward = (on with { R = 0 } - hull.MiddleAt(at) with { R = 0 }).Unit();
        return on + (outward * (strand.Groove - tucked - wall));
    }

    /// <summary>How far it is from the crown down to a row, at least one dot.</summary>
    private static double WayOf(double row, double crown) => Math.Max(crown + 1, row) - crown;

    /// <summary>How many degrees a strand has turned when it has gone this share of the way to its tip.</summary>
    private static double Turned(Strand strand, double gone) => strand.Flow * gone * gone * (2 - gone);

    /// <summary>
    /// Refuses neighbours that pass each other on the way, at any row both of them reach: the skin would fold over itself.
    /// The one with the shorter way turns sooner, so that happens though they end side by side.
    /// </summary>
    private void RefuseCrossings(double crown, CancellationToken cancellationToken)
    {
        if (_flow is not FileNode flow)
            return;
        int rows = _steps - CapRows;
        for (int j = 0; j < _strands.Length; j++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Strand one = _strands[j];
            bool isLast = j + 1 == _strands.Length;
            if (isLast && _arc is not null)
                break;
            Strand next = isLast ? _strands[0] with { Angle = _strands[0].Angle + 360 } : _strands[j + 1];
            double both = Math.Min(WayOf(one.Hem, crown), WayOf(next.Hem, crown));
            for (int row = 1; row <= rows; row++)
            {
                double down = both * row / rows;
                if (AngleAt(next, down) > AngleAt(one, down))
                    continue;
                throw flow.Refuse(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"the hair that leaves the crown at {one.Angle:0.#} and at {next.Angle:0.#} degrees would cross on its way down: the shorter one turns sooner, so make them more alike in length, with hem, tips or uneven, or give less flow there"
                    )
                );
            }
        }

        double AngleAt(Strand strand, double down) =>
            strand.Angle + Turned(strand, Math.Pow(down / WayOf(strand.Tip, crown), 1 / 1.2));
    }

    /// <summary>Closes hair that goes all round: two rings further in and up, where they are not seen, and lids.</summary>
    private Surface CloseRing(List<Spot> places, LoftShape hull, double crown, CancellationToken cancellationToken)
    {
        int count = _strands.Length;
        Spot[] hem = [.. places.TakeLast(count)];
        foreach ((double size, double up) in ((double, double)[])[(0.88, 0.03), (0.6, 0.12)])
        foreach (Spot place in hem)
        {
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

    /// <summary>
    /// Closes hair over an arc: a second skin under the first that meets it at the hem and at the first and the last
    /// strand, both beginning in the same point at the parting.
    /// </summary>
    private Surface CloseArc(List<Spot> places, LoftShape hull, double crown, CancellationToken cancellationToken)
    {
        int count = _strands.Length;
        int last = count - 1;
        double[] along = new double[(int)Points];
        double[] across = new double[along.Length];
        for (int i = 0; i < places.Count; i++)
            (along[i], across[i]) = ((double)(i / count) / (_steps - 1), (double)(i % count) / last);

        int parting = places.Count;
        across[parting] = 0.5;
        places.Add(new Spot(_parting.X, _parting.Y, hull.TopAt(_parting.X, _parting.Y, crown)));
        int inner = places.Count;
        for (int row = 0; row + 1 < _steps; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double share = (row + 1.0) / _steps;
            double thinner = Soft(4 * share) * Soft(4 * (1 - share));
            for (int j = 1; j < last; j++)
            {
                double deepest = _strands[j].Groove + _bulge + Wall;
                double wall = deepest * thinner * Soft(2.0 * Math.Min(j, last - j) / _columns);
                (along[places.Count], across[places.Count]) = (along[(row * count) + j], across[j]);
                places.Add(PlaceOf(hull, crown, row, _strands[j], wall));
            }
        }

        var faces = new List<Face>(2 * _steps * last);
        for (int j = 0; j < last; j++)
        {
            faces.Add(new Face(parting, j, j + 1));
            faces.Add(new Face(parting, Under(0, j + 1), Under(0, j)));
        }

        for (int row = 0; row + 1 < _steps; row++)
        for (int j = 0; j < last; j++)
        {
            int at = (row * count) + j;
            faces.Add(new Face(at, at + count, at + count + 1, at + 1));
            (int a, int b, int c, int d) = (Under(row, j), Under(row, j + 1), Under(row + 1, j + 1), Under(row + 1, j));
            if (row + 2 < _steps || (j > 0 && j + 1 < last))
            {
                faces.Add(new Face(a, b, c, d));
                continue;
            }

            // At the two ends of the hem three corners lie on the edge. A cut between two of them would fall on the
            // outer skin's, so this one starts from the fourth.
            faces.AddRange(j == 0 ? [new Face(b, c, d), new Face(b, d, a)] : [new Face(a, b, c), new Face(a, c, d)]);
        }

        return new Surface([.. places], along, across, faces, isRing: false);

        int Under(int row, int j) =>
            j == 0 || j == last || row + 1 == _steps ? (row * count) + j : inner + (row * (count - 2)) + j - 1;

        static double Soft(double share) => Math.Sin(Math.PI / 2 * Math.Min(1, share));
    }

    /// <summary>The strands of a row: those of all locks, and for an arc the last lock's far edge.</summary>
    private Strand[] ReadStrands(Dice dice)
    {
        LoftShape.AngleTable? flow = _flow is FileNode table ? new LoftShape.AngleTable(table, 360) : null;
        LoftShape.AngleTable? lean = Lean.Find(_node) is FileNode leanNode ? new LoftShape.AngleTable(leanNode, 1) : null;
        double[] uneven = [.. dice.Next(_locks).Select(number => number * 0.4 * _uneven)];
        double[] longer = [.. dice.Next(_locks).Select(number => number * 2 * _uneven * _tips)];
        var strands = new Strand[(_locks * _columns) + (_arc is null ? 0 : 1)];
        for (int j = 0; j < strands.Length; j++)
        {
            int k = Math.Min(j / _columns, _locks - 1);
            double share = (double)(j - (k * _columns)) / _columns;
            double edge = EdgeOf(k);
            double wide = EdgeOf(k + 1) - edge;
            double angle = edge + (wide * share);
            double turn = flow?.TurnAt(angle) ?? 0;
            double off = Math.Abs((2 * share) - 1);
            // Two neighbours meet in one groove, which hangs as long as both of them do on the mean.
            int beside = k + (share < 0.5 ? -1 : 1);
            beside = _arc is null ? (beside + _locks) % _locks : Math.Clamp(beside, 0, _locks - 1);
            double length = double.Lerp(longer[k], longer[beside], off / 2);
            double tip = _hem.At(angle + turn) + length;
            // Both edges are a groove two locks share, so a tip keeps a column away from them.
            double leant = lean?.TurnAt(edge + (wide / 2)) ?? 0;
            double tipShare = Math.Clamp(0.5 + (0.5 * leant), 1.0 / _columns, 1 - (1.0 / _columns));
            double fromTip = share < tipShare ? (tipShare - share) / tipShare : (share - tipShare) / (1 - tipShare);
            strands[j] = new Strand(
                angle,
                turn,
                _bulge * (Math.Pow(Math.Sin(Math.PI * share), 0.55) - 1),
                tip,
                tip - (_tips * Math.Pow(fromTip, 1.5))
            );
        }

        for (int j = 0; j < strands.Length && flow is not null; j++)
        {
            Strand one = strands[j];
            bool isLast = j + 1 == strands.Length;
            if (isLast && _arc is not null)
                break;
            Strand next = isLast ? strands[0] with { Angle = strands[0].Angle + 360 } : strands[j + 1];
            if (next.Angle + next.Flow <= one.Angle + one.Flow)
                throw _flow!.Value.Refuse(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"the hair that leaves the crown at {one.Angle:0.#} and at {next.Angle:0.#} degrees would cross on its way down: let the flow fall by less than a degree for each degree round the head"
                    )
                );
        }

        return strands;

        double EdgeOf(int lock_) =>
            _arc is (double from, double to)
                ? from + ((to - from) * (lock_ == 0 || lock_ == _locks ? lock_ : lock_ + uneven[lock_]) / _locks)
                : (lock_ + 0.35 + uneven[lock_ % _locks]) * 360 / _locks;
    }

    /// <summary>One line of points from the parting to the hem.</summary>
    /// <param name="Angle">Where it leaves the crown.</param>
    /// <param name="Flow">How many degrees it goes on from there to the hem.</param>
    /// <param name="Groove">Its depth in its groove: 0 on the hull, below 0 inside.</param>
    /// <param name="Tip">The row where it would have gone the whole flow: that of the tip of its lock.</param>
    /// <param name="Hem">The row where it ends, before it is held below the crown.</param>
    private readonly record struct Strand(double Angle, double Flow, double Groove, double Tip, double Hem);
}
