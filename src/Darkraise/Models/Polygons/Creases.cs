using System.Runtime.InteropServices;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Semi-sharp creases in Catmull-Clark subdivision (DeRose, Kass and Truong 1998, as OpenSubdiv documents them): an edge has
/// a sharpness, which loses one a level; while any is left the edge is refined as a border would be, and by the part that
/// is left when that is less than one.
/// </summary>
internal static class Creases
{
    /// <summary>The sharpness of an edge that never becomes smooth.</summary>
    public const double Endless = double.PositiveInfinity;

    // The sharpness a crease of just under 1 comes to; modelling programs reckon ten times the square of the crease.
    private const double Most = 10;

    // Where a crease ends inside a surface, the smooth mask is taken on this level, as OpenSubdiv does by default.
    private const int EndLevel = 3;

    /// <summary>The sharpness of a crease from 0, none, to 1, for ever.</summary>
    public static double Sharpness(double crease) => crease >= 1 ? Endless : Most * crease * crease;

    /// <summary>What is left one level on.</summary>
    public static double After(double sharpness) => Math.Max(0, sharpness - 1);

    /// <summary>The place of a point on the limit surface.</summary>
    /// <param name="ring">The point and what lies round it on some level; it is used up.</param>
    /// <param name="level">That level.</param>
    /// <param name="to">Takes the place.</param>
    public static void OnLimit(CreaseRing ring, int level, Span<double> to)
    {
        while (ring.IsCreased && (level < EndLevel || ring.Fades))
        {
            ring.Refine();
            level++;
        }

        ring.OnLimit(to);
    }

    /// <summary>
    /// How much of a point follows each rule on the next level: it stays where three creases meet, slides along two, and is
    /// smooth else, and a rule that ends with this level holds only by the part of the sharpness that is left.
    /// </summary>
    /// <param name="spokes">The sharpness of each edge at the point, <see cref="Endless"/> for a border.</param>
    public static CreaseRule RuleOf(ReadOnlySpan<double> spokes)
    {
        int now = 0;
        int then = 0;
        double fading = 0;
        foreach (double sharpness in spokes)
        {
            now += sharpness > 0 ? 1 : 0;
            then += After(sharpness) > 0 ? 1 : 0;
            fading += sharpness is > 0 and <= 1 ? sharpness : 0;
        }

        double share = now == then ? 1 : fading / (now - then);
        double rest = 1 - share;
        return new CreaseRule(
            (now < 2 ? share : 0) + (then < 2 ? rest : 0),
            (now == 2 ? share : 0) + (then == 2 ? rest : 0),
            (now > 2 ? share : 0) + (then > 2 ? rest : 0),
            // Along the two that are there now, or along the two that are left of more.
            now == 2
                ? 0
                : 1
        );
    }
}

/// <summary>How much of a point each rule makes; together 1.</summary>
/// <param name="Smooth">The rule of a smooth surface.</param>
/// <param name="Along">That of a border, along two creases.</param>
/// <param name="Stays">None: it stays.</param>
/// <param name="Over">The two creases are the edges sharper than this.</param>
internal readonly record struct CreaseRule(double Smooth, double Along, double Stays, double Over);

/// <summary>A point of a level on which all faces are squares, with the points round it, which can be refined by itself.</summary>
/// <param name="width">How many numbers a point has.</param>
internal sealed class CreaseRing(int width)
{
    private readonly double[] _own = new double[width];
    private readonly List<double> _sharp = [];
    private readonly List<(int A, int B)> _faces = [];
    private double[] _spokes = [];
    private double[] _across = [];

    /// <summary>Whether an edge at the point is a crease that is no border.</summary>
    public bool IsCreased { get; private set; }

    /// <summary>Whether one of them will be smooth some day.</summary>
    public bool Fades => _sharp.Exists(sharpness => sharpness > 0 && !double.IsInfinity(sharpness));

    /// <summary>Begins anew at a point.</summary>
    /// <param name="own">Its place.</param>
    /// <param name="spokes">How many edges it has.</param>
    /// <param name="faces">How many faces.</param>
    public void Begin(ReadOnlySpan<double> own, int spokes, int faces)
    {
        own.CopyTo(_own);
        _sharp.Clear();
        _faces.Clear();
        IsCreased = false;
        if (_spokes.Length < spokes * width)
            _spokes = new double[spokes * width];
        if (_across.Length < faces * width)
            _across = new double[faces * width];
    }

    /// <summary>Adds an edge.</summary>
    public void AddSpoke(ReadOnlySpan<double> end, double sharpness, bool isBorder)
    {
        end.CopyTo(_spokes.AsSpan(_sharp.Count * width));
        _sharp.Add(isBorder ? Creases.Endless : sharpness);
        IsCreased |= !isBorder && sharpness > 0;
    }

    /// <summary>Adds a face between two of the edges, by their numbers.</summary>
    public void AddFace(int a, int b, ReadOnlySpan<double> across)
    {
        across.CopyTo(_across.AsSpan(_faces.Count * width));
        _faces.Add((a, b));
    }

    /// <summary>One level on, the point and what then lies round it.</summary>
    public void Refine()
    {
        for (int face = 0; face < _faces.Count; face++)
        {
            (int a, int b) = _faces[face];
            for (int i = 0; i < width; i++)
                _across[(face * width) + i] =
                    (_own[i] + _spokes[(a * width) + i] + _across[(face * width) + i] + _spokes[(b * width) + i]) / 4;
        }

        Span<double> moved = stackalloc double[width];
        Move(moved);
        for (int spoke = 0; spoke < _sharp.Count; spoke++)
        {
            double share = Math.Min(1, _sharp[spoke]);
            for (int i = 0; i < width; i++)
                _spokes[(spoke * width) + i] = (_own[i] + _spokes[(spoke * width) + i]) * ((share / 2) + ((1 - share) / 4));
        }

        for (int face = 0; face < _faces.Count; face++)
        {
            Pull(_faces[face].A, face);
            Pull(_faces[face].B, face);
        }

        moved.CopyTo(_own);
        for (int spoke = 0; spoke < _sharp.Count; spoke++)
            _sharp[spoke] = Creases.After(_sharp[spoke]);

        void Pull(int spoke, int face)
        {
            double share = (1 - Math.Min(1, _sharp[spoke])) / 4;
            for (int i = 0; i < width; i++)
                _spokes[(spoke * width) + i] += _across[(face * width) + i] * share;
        }
    }

    /// <summary>Where the point lies on the limit surface when its creases stay as they are.</summary>
    public void OnLimit(Span<double> to)
    {
        double n = _sharp.Count;
        int creases = _sharp.Count(sharpness => sharpness > 0);
        double own =
            creases < 2 ? n / (n + 5)
            : creases == 2 ? 4.0 / 6
            : 1;
        for (int i = 0; i < width; i++)
            to[i] = _own[i] * own;
        if (creases > 2)
            return;
        for (int spoke = 0; spoke < _sharp.Count; spoke++)
        {
            double share =
                creases < 2 ? 4 / (n * (n + 5))
                : _sharp[spoke] > 0 ? 1.0 / 6
                : 0;
            for (int i = 0; i < width; i++)
                to[i] += _spokes[(spoke * width) + i] * share;
        }

        for (int face = 0; creases < 2 && face < _faces.Count; face++)
        for (int i = 0; i < width; i++)
            to[i] += _across[(face * width) + i] / (n * (n + 5));
    }

    /// <summary>The point one level on; the middles of its faces are there already.</summary>
    private void Move(Span<double> moved)
    {
        CreaseRule rule = Creases.RuleOf(CollectionsMarshal.AsSpan(_sharp));
        double smooth = rule.Smooth;
        double n = _sharp.Count;
        for (int i = 0; i < width; i++)
            moved[i] = _own[i] * ((smooth * (n - 2) / n) + (rule.Along * 0.75) + rule.Stays);
        for (int spoke = 0; spoke < _sharp.Count; spoke++)
        {
            double share = (smooth / (n * n)) + (_sharp[spoke] > rule.Over ? rule.Along / 8 : 0);
            for (int i = 0; i < width; i++)
                moved[i] += _spokes[(spoke * width) + i] * share;
        }

        for (int face = 0; face < _faces.Count; face++)
        for (int i = 0; i < width; i++)
            moved[i] += _across[(face * width) + i] * smooth / (n * _faces.Count);
    }
}
