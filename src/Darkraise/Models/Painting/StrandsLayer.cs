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

    public static readonly LayerKind Kind = new(
        new FormatPage(
            "strands",
            "Fine light and dark lines that run along the shape from its beginning to its end: hair, fur, threads. No two parts get the same ones. Without a key that says where they are everywhere. Not for a melt.",
            [Light, Dark, Count, By, Dice.Seed, .. Strength.PlaceKeys],
            """
            { "name": "tail", "shape": "tube", "colour": "#4A3428", "columns": 14, "rough": 0.4,
              "path": [[0, 20, 40, 5], [0, 32, 60, 9], [0, 34, 100, 8], [0, 30, 130, 0.5]],
              "paint": [{ "kind": "strands", "dark": "#20140E", "light": "#8A6450", "count": 14, "by": 0.8 },
                        { "kind": "strands", "light": "#C8A080", "count": 24, "seed": 2, "along": { "0.2": 0, "0.35": 1, "0.5": 0 } }] }
            """
        ),
        (node, part) => new StrandsLayer(node, part)
    );

    private readonly Vector3? _light;
    private readonly Vector3? _dark;
    private readonly double _by;
    private readonly Strength _strength;
    private readonly Lines _broad;
    private readonly Lines _fine;
    private readonly Lines _shine;

    private StrandsLayer(FileNode node, PaintedPart part)
    {
        if (!part.HasPlaces)
            throw FigureFormat.LayerKindKey.Need(node).Refuse("a melt has no strands: " + Strength.NoPlaces);
        _light = Light.Find(node) is FileNode light ? part.ColourOf(light) : null;
        _dark = Dark.Find(node) is FileNode dark ? part.ColourOf(dark) : null;
        if (_light is null && _dark is null)
            throw node.Refuse("it needs 'light' or 'dark', the colour of its lines");
        int count = Count.Read(node) ?? UsualCount;
        _by = By.Read(node);
        _strength = new Strength(node);
        var dice = new Dice((Dice.Seed.Read(node) ?? 1) ^ HashOf(part.Name));
        _broad = new Lines(count, dice);
        _fine = new Lines((count * 5) / 2, dice);
        _shine = new Lines((count * 3) / 2, dice);
    }

    public override (Vector3 Colour, double Share) At(in PaintPoint point)
    {
        double by = _by * _strength.At(point.Place, point.Along, point.Across);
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

    /// <summary>A number out of a name that is the same on every system.</summary>
    private static int HashOf(string name)
    {
        uint hash = 2166136261;
        foreach (char letter in name)
            hash = (hash ^ letter) * 16777619;
        return (int)hash;
    }

    /// <summary>Numbers that change fast across a shape and slowly along it.</summary>
    private sealed class Lines(int count, Dice dice)
    {
        /// <summary>The stretches a line has along the shape, each a little lighter or darker than the one before.</summary>
        private const int Stretches = 4;

        private readonly double[] _numbers = dice.Next(count * (Stretches + 1));

        /// <summary>The number at a place, from -1 to 1; the last line of a row goes over into the first.</summary>
        public double At(in PaintPoint point)
        {
            (int line, double toNext) = Split(point.Across * count);
            (int stretch, double toBelow) = Split(Math.Clamp(point.Along, 0, 1) * Stretches);
            int below = Math.Min(stretch + 1, Stretches);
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
