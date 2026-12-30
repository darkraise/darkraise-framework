using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>
/// Folds side by side in each row of a cloth. A point moves along its row and out of the skin, so that cloth can fold over
/// itself, and what stands out from a skirt lifts its hem.
/// </summary>
[Experimental("DRMODEL001")]
internal abstract class RowModifier : Modifier
{
    private const int MostFolds = 1000;

    private static readonly CountKey Count = new("count", 1, MostFolds, null, "How many there are in a row.");
    private static readonly NumberKey Depth = new(
        "depth",
        0,
        1000,
        null,
        "How deep they are at full strength, from the outermost place to the innermost, in dots. Without rows or along they grow from nothing at the shape's beginning to full at its end."
    );
    private static readonly NumberKey Irregular = new(
        "irregular",
        0,
        1,
        0.5,
        "How much they differ in width and depth; 0 makes all alike."
    );

    /// <summary>The keys both have.</summary>
    protected static readonly FormatKey[] Shared = [Count, Depth, Irregular, Dice.Seed, .. Strength.Keys];

    private readonly double _depth;
    private readonly Strength _strength;
    private readonly double[] _wider;
    private readonly double[] _deeper;

    protected RowModifier(FileNode node)
    {
        Count.Need(node);
        Folds = Count.Read(node)!.Value;
        _depth = Depth.Read(node);
        _strength = new Strength(node, grows: true);
        double irregular = Irregular.Read(node);
        var dice = new Dice(Dice.Seed.Read(node) ?? 1);
        _wider = [.. dice.Next(Folds).Select(number => number * irregular * 0.3)];
        _deeper = [.. dice.Next(Folds).Select(number => number * irregular * 0.4)];
    }

    /// <summary>The folds of a row.</summary>
    protected int Folds { get; }

    /// <summary>Whether a row's second half is its first half seen in a mirror.</summary>
    protected virtual bool IsPaired => false;

    /// <summary>
    /// The cut through one fold: where in it a point comes to lie that lay at <paramref name="share"/>, and how far out,
    /// from 0 at the innermost place to 1 at the outermost. Both go on from one fold to the next.
    /// </summary>
    protected abstract (double Place, double Out) CutAt(double share);

    /// <summary>How much of the way along the row a point goes at a strength.</summary>
    protected abstract double SlideAt(double strength);

    public override Surface Change(Surface surface, Others others, CancellationToken cancellationToken)
    {
        int columns = surface.RowPoints;
        Spot[] normals = surface.Normals(cancellationToken);
        Spot[] places = [.. surface.Places];
        int folds = IsPaired ? Folds / 2 : Folds;
        double middle = MiddleOut();
        for (int first = 0; first + columns <= places.Length; first += columns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int j = 0; j < columns; j++)
            {
                double strength = _strength.At(surface, first + j);
                if (strength == 0)
                    continue;
                // The folds share the points of a row evenly, however wide the angle between two is.
                double across = (double)j / (surface.IsRing ? columns : columns - 1);
                bool isSecond = IsPaired && across > 0.5;
                double way = (IsPaired ? 2 * (isSecond ? 1 - across : across) : across) * folds;
                int fold = Math.Min((int)way, folds - 1);
                double share = way - fold;
                (double place, double reach) = CutAt(share);
                double inner = Math.Sin(Math.PI * share);
                inner *= inner; // Nothing at a fold's ends, where it meets the next.
                place += _wider[fold] * inner;
                reach = middle + ((reach - middle) * (1 + (_deeper[fold] * inner)));
                double slid = (fold + share + ((place - share) * SlideAt(strength))) / folds;
                if (IsPaired)
                    slid = isSecond ? 1 - (slid / 2) : slid / 2;
                Spot outward = Between(normals, slid).Unit();
                places[first + j] = Between(surface.Places, slid) + (outward * ((reach - middle) * _depth * strength));
            }

            Spot Between(Spot[] row, double slid)
            {
                double at = slid * (surface.IsRing ? columns : columns - 1);
                if (!surface.IsRing)
                    at = Math.Clamp(at, 0, columns - 1);
                int before = (int)Math.Floor(at);
                double share = at - before;
                return (row[first + Wrapped(before)] * (1 - share)) + (row[first + Wrapped(before + 1)] * share);
            }
        }

        return surface.With(places);

        int Wrapped(int column) => surface.IsRing ? ((column % columns) + columns) % columns : Math.Min(column, columns - 1);
    }

    /// <summary>How far out a fold lies on the whole, so that the cloth keeps its size.</summary>
    private double MiddleOut()
    {
        const int Samples = 64;
        double sum = 0;
        for (int i = 0; i < Samples; i++)
            sum += CutAt((double)i / Samples).Out;
        return sum / Samples;
    }
}

/// <summary>Pressed pleats, each folded back under the next.</summary>
[Experimental("DRMODEL001")]
internal sealed class PleatsModifier : RowModifier
{
    /// <summary>The points of a row one pleat needs: its flat front, both edges and the way back.</summary>
    private const int PointsEach = 8;

    private static readonly NumberKey Under = new(
        "under",
        0,
        0.9,
        0.2,
        "How far a pleat goes back under itself, as a share of its width."
    );
    private static readonly FlagKey Paired = new(
        "paired",
        true,
        "Whether the pleats run from a ring's front to its back on both sides alike, which needs an even count; else all lie the same way round."
    );

    public static readonly ModifierKind Kind = new(
        new FormatPage(
            "pleats",
            "Pressed pleats in a skirt, each with a flat front that folds back under itself. The shape gives the skirt as it would hang without them, and its columns: 8 for each pleat, or a multiple of that.",
            [.. Shared, Under, Paired],
            """
            { "name": "skirt", "shape": "loft", "lids": false, "columns": 128, "steps": 5,
              "rows": { "118": [-17, 17, -13, 14], "160": [-46, 46, -40, 44] },
              "modifiers": [{ "kind": "pleats", "count": 16, "depth": 7, "along": { "0": 0.1, "1": 1 } },
                            { "kind": "thickness", "by": 1 }] }
            """
        ),
        node => new PleatsModifier(node)
    );

    private readonly double[] _places;

    private static readonly double[] Outs = [0.955, 1, 0.86, 0.605, 0.32, 0, 0.255, 0.70, 0.955];

    private PleatsModifier(FileNode node)
        : base(node)
    {
        double under = Under.Read(node);
        IsPaired = Paired.Read(node);
        if (IsPaired && Folds % 2 != 0)
            throw node.Refuse("pleats that are paired need an even count; give another count or \"paired\": false");
        double edge = 0.445 + (under / 2);
        double inner = 0.445 - (under / 2);
        _places =
        [
            0,
            0.51 * edge,
            0.92 * edge,
            edge,
            0.445,
            inner,
            inner + (0.36 * (1 - inner)),
            inner + (0.63 * (1 - inner)),
            1,
        ];
    }

    protected override bool IsPaired { get; }

    public override int LeastRowPoints => PointsEach * Folds;

    protected override (double Place, double Out) CutAt(double share)
    {
        double at = share * PointsEach;
        int i = Math.Min((int)at, PointsEach - 1);
        double rest = at - i;
        return (_places[i] + ((_places[i + 1] - _places[i]) * rest), Outs[i] + ((Outs[i + 1] - Outs[i]) * rest));
    }

    // The pleats are laid before they stand out: at a quarter of the depth they already go half the way.
    protected override double SlideAt(double strength) => Math.Sqrt(strength);
}

/// <summary>Waves of cloth held together above.</summary>
[Experimental("DRMODEL001")]
internal sealed class GathersModifier : RowModifier
{
    private static readonly NumberKey Lean = new(
        "lean",
        -0.4,
        0.4,
        0.15,
        "How far the waves lean over sideways at full strength, as a share of their width; below 0 the other way. Past 0.16 they fold over."
    );

    public static readonly ModifierKind Kind = new(
        new FormatPage(
            "gathers",
            "Round waves in cloth that is held together above and falls free below: a wide skirt, a veil, a frill. The shape gives the cloth as it would hang without them, with 4 columns or more for each wave; 8 look round.",
            [.. Shared, Lean],
            """
            { "name": "veil", "shape": "loft", "arc": [20, 160], "columns": 57, "steps": 7,
              "rows": { "100": [-20, 20, -18, 18], "160": [-40, 40, -36, 38] }, "bottom": { "20": 108, "60": 150, "120": 155, "160": 112 },
              "modifiers": [{ "kind": "gathers", "count": 7, "depth": 8, "across": { "0": 0, "0.15": 1, "0.85": 1, "1": 0 } },
                            { "kind": "thickness", "by": 1 }] }
            """
        )
        {
            Advice =
            [
                "A frill that hangs from a waist looks stiff when its waves grow evenly. Let them begin at nothing and stay weak for the first half of the way, with a table by along of three places.",
            ],
        },
        node => new GathersModifier(node)
    );

    private readonly double _lean;

    private GathersModifier(FileNode node)
        : base(node) => _lean = Lean.Read(node);

    public override int LeastRowPoints => 4 * Folds;

    protected override (double Place, double Out) CutAt(double share)
    {
        (double sin, double cos) = Math.SinCos(Math.Tau * share);
        return (share - (_lean * cos), 0.5 + (0.5 * sin));
    }

    protected override double SlideAt(double strength) => strength;
}
