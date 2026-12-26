using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>Lays a sheet onto parts that stand before it.</summary>
[Experimental("DRMODEL001")]
internal sealed class LayModifier : Modifier
{
    private static readonly NumberKey Above = new(
        "above",
        -1000,
        1000,
        1,
        "How far above the other skin it lies, in dots. A thickness grows inwards, so give at least as much as that."
    );
    private static readonly CountKey Smooth = new(
        "smooth",
        0,
        100,
        "2",
        "With from: how often it is pulled tight, so that it goes over grooves instead of into them."
    );

    public static readonly ModifierKind Kind = new(
        new FormatPage(
            "lay",
            "Lays a sheet onto other parts, nowhere under their skin: a ribbon on a skirt, a collar on a shirt, a patch. It comes before the thickness. A lock or a strap that is a tube has the keys on, from and above itself.",
            [LyingKeys.On, LyingKeys.From, Above, Smooth, .. Strength.Keys],
            """
            { "name": "belly", "shape": "loft", "columns": 32, "steps": 12,
              "rows": { "100": [-16, 16, -12, 12], "125": [-20, 20, -19, 14], "150": [-17, 17, -13, 13] } },
            { "name": "ribbon", "shape": "outlines", "columns": 4, "steps": 10,
              "lines": [[[-6, 0, 104], [-1, 0, 104]], [[-10, 0, 146], [-3, 0, 146]]],
              "modifiers": [{ "kind": "lay", "on": "belly", "from": "front", "above": 1.5 }, { "kind": "thickness", "by": 1 }] }
            """
        ),
        node => new LayModifier(node)
    );

    private readonly FileNode _node;
    private readonly List<PartRef> _on;
    private readonly (string Word, Spot Direction)? _from;
    private readonly double _above;
    private readonly int _smooth;
    private readonly Strength _strength;

    private LayModifier(FileNode node)
    {
        _node = node;
        _on = LyingKeys.ReadOn(LyingKeys.On.Need(node));
        _from = LyingKeys.ReadFrom(node);
        _above = Above.Read(node);
        _smooth = Smooth.Read(node) ?? 2;
        _strength = new Strength(node);
    }

    public override bool NeedsSheet => true;

    public override IReadOnlyList<PartRef> Needs => _on;

    public override Surface Change(Surface surface, Others others, CancellationToken cancellationToken)
    {
        Ground ground = others.On(_on, cancellationToken);
        Spot[] laid = _from is (string word, Spot direction)
            ? ground.Drop(surface, direction, _above, _smooth, cancellationToken)
                ?? throw _node.Refuse($"looked at from {Side(word)}, no point of it lies over {ground.Names}")
            : ground.Wrap(surface, _above, cancellationToken);
        for (int i = 0; i < laid.Length; i++)
        {
            double strength = _strength.At(surface, i);
            if (strength < 1)
                laid[i] = (surface.Places[i] * (1 - strength)) + (laid[i] * strength);
        }

        return surface.With(laid);
    }

    /// <summary>A side as words.</summary>
    public static string Side(string word) => word is "above" or "below" ? word : "the " + word;
}
