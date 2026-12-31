using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>Fine light and dark lines along a shape, irregular by a seed.</summary>
[Experimental("DRMODEL001")]
internal sealed class StrandsLayer : PaintLayer
{
    private const int UsualCount = 16;

    private static readonly FormatKey Light = new(
        "light",
        "a name out of colours, or \"#RRGGBB\"",
        "The colour of the light lines; without it there are none. One of the two has to be there."
    );
    private static readonly FormatKey Dark = new(
        "dark",
        "a name out of colours, or \"#RRGGBB\"",
        "The colour of the dark lines; without it there are none."
    );
    private static readonly CountKey Count = new(
        "count",
        2,
        500,
        "16",
        "About how many lines lie side by side across the shape, finer ones between them. Closer than 4 dots each they run together."
    );

    private static readonly NumberKey Ragged = new(
        "ragged",
        0,
        1,
        0,
        "With rows or along: how far each line begins and ends at a place of its own, so that a band of sheen has a torn edge instead of a straight one. At 1 it is up to half the way from the table's first place to its last, up or down."
    );

    public static readonly LayerKind Kind = new(
        new FormatPage(
            "strands",
            "Fine light and dark lines that run along the shape from its beginning to its end: hair, fur, threads. No two parts get the same ones, nor do the two sides of a mirror. Without a key that says where they are everywhere. Not for a melt.",
            [Light, Dark, Count, By, Dice.Seed, Ragged, .. Strength.PlaceKeys],
            """
            { "name": "tail", "shape": "tube", "colour": "#4A3428", "columns": 14, "rough": 0.4,
              "path": [[0, 20, 40, 5], [0, 32, 60, 9], [0, 34, 100, 8], [0, 30, 130, 0.5]],
              "paint": [{ "kind": "strands", "dark": "#20140E", "light": "#8A6450", "count": 14, "by": 0.8 },
                        { "kind": "strands", "light": "#C8A080", "count": 24, "seed": 2, "along": { "0.2": 0, "0.35": 1, "0.5": 0 }, "ragged": 0.6 }] }
            """
        )
        {
            Advice =
            [
                "Lines finer than two texels of the sheet break into dots: lower the count, or give the part more detail. The answer of a build tells the texels in a dot, for a part whose detail is 1.",
                "A band of sheen on hair is a layer of light lines alone whose rows go up and down again, with ragged at 1. A ramp in the same rows below it, weak, makes it calm.",
            ],
        },
        (node, part) => new StrandsLayer(node, part)
    );

    private readonly Vector3? _light;
    private readonly Vector3? _dark;
    private readonly double _by;
    private readonly Strength _strength;
    private readonly double _ragged;
    private readonly int _count;

    /// <summary>What the numbers of the part a mirror made begin with.</summary>
    private readonly int _mirrorSeed;
    private readonly Lines _broad;
    private readonly Lines _fine;
    private readonly Lines _shine;

    /// <summary>How far up each line's beginning and end are moved.</summary>
    private readonly Lines _first;
    private readonly Lines _last;

    private StrandsLayer(FileNode node, PaintedPart part)
    {
        if (!part.HasPlaces)
            throw FigureFormat
                .LayerKindKey.Need(node)
                .Refuse(
                    $"a melt has no strands: {Strength.NoPlaces}; draw them with 'line' instead, or make it of another shape"
                );
        _light = Light.Find(node) is FileNode light ? part.ColourOf(light) : null;
        _dark = Dark.Find(node) is FileNode dark ? part.ColourOf(dark) : null;
        if (_light is null && _dark is null)
            throw node.Refuse("it needs 'light' or 'dark', the colour of its lines");
        _count = Count.Read(node) ?? UsualCount;
        _by = By.Read(node);
        _strength = new Strength(node);
        _ragged = Ragged.Read(node);
        if (_ragged > 0 && !_strength.HasEnds)
            throw Ragged.Need(node).Refuse("this needs 'rows' or 'along', whose ends it tears");
        int seed = Dice.Seed.Read(node) ?? 1;
        _mirrorSeed = seed ^ HashOf(part.Name + " mirrored");
        (_broad, _fine, _shine, _first, _last) = Throw(seed ^ HashOf(part.Name));
    }

    /// <summary>The same strands for the part a mirror made, with numbers of its own.</summary>
    private StrandsLayer(StrandsLayer typed)
    {
        (_light, _dark, _by, _strength) = (typed._light, typed._dark, typed._by, typed._strength);
        (_ragged, _count, _mirrorSeed) = (typed._ragged, typed._count, typed._mirrorSeed);
        (_broad, _fine, _shine, _first, _last) = Throw(_mirrorSeed);
    }

    public override PaintLayer For(FigureFile file, in PaintedMesh mesh, ParallelOptions parallel) =>
        mesh.IsMirrored ? new StrandsLayer(this) : this;

    public override (Vector3 Colour, double Share) At(in PaintPoint point)
    {
        (double First, double Last) ends =
            _ragged > 0 ? (_first.At(point) * _ragged / 2, _last.At(point) * _ragged / 2) : default;
        double by = _by * _strength.At(point.Place, point.Along, point.Across, ends);
        if (by <= 0)
            return (default, 0);
        double dark = 0;
        if (_dark is not null)
        {
            double broad = Math.Clamp(_broad.At(point) * 1.6, 0, 1) * 0.7;
            double fine = Math.Clamp(_fine.At(point) * 1.6, 0, 1) * 0.4;
            dark = by * (1 - ((1 - broad) * (1 - fine)));
        }

        double light = _light is null ? 0 : by * Math.Clamp((_shine.At(point) - 0.1) * 1.4, 0, 1);

        // The light lines lie over the dark ones; together they are one colour with one share.
        double under = dark * (1 - light);
        double share = under + light;
        return share <= 0
            ? (default, 0)
            : (((_dark ?? default) * (float)(under / share)) + ((_light ?? default) * (float)(light / share)), share);
    }

    private (Lines Broad, Lines Fine, Lines Shine, Lines First, Lines Last) Throw(int seed)
    {
        var dice = new Dice(seed);
        int shine = (_count * 3) / 2;
        return (
            new Lines(_count, 4, dice),
            new Lines((_count * 5) / 2, 4, dice),
            new Lines(shine, 4, dice),
            new Lines(shine, 0, dice),
            new Lines(shine, 0, dice)
        );
    }

    /// <summary>A number out of a name that is the same on every system.</summary>
    private static int HashOf(string name)
    {
        uint hash = 2166136261;
        foreach (char letter in name)
            hash = (hash ^ letter) * 16777619;
        return (int)hash;
    }

    /// <summary>Numbers that change fast across a shape and slowly along it.</summary>
    /// <param name="count">The lines.</param>
    /// <param name="stretches">The stretches a line has along the shape, each a little lighter or darker than the one before; 0 when it is the same all along.</param>
    /// <param name="dice">Where the numbers come from.</param>
    private sealed class Lines(int count, int stretches, Dice dice)
    {
        private readonly double[] _numbers = dice.Next(count * (stretches + 1));

        /// <summary>The number at a place, from -1 to 1; the last line of a row goes over into the first.</summary>
        public double At(in PaintPoint point)
        {
            (int line, double toNext) = Split(point.Across * count);
            (int stretch, double toBelow) = Split(Math.Clamp(point.Along, 0, 1) * stretches);
            int below = Math.Min(stretch + 1, stretches);
            return double.Lerp(Row(stretch, line, toNext), Row(below, line, toNext), toBelow);
        }

        private double Row(int stretch, int line, double toNext) =>
            double.Lerp(_numbers[(stretch * count) + (line % count)], _numbers[(stretch * count) + ((line + 1) % count)], toNext);

        private static (int Whole, double Part) Split(double value)
        {
            int whole = Math.Max(0, (int)value);
            double rest = Math.Clamp(value - whole, 0, 1);
            return (whole, rest * rest * (3 - (2 * rest)));
        }
    }
}
