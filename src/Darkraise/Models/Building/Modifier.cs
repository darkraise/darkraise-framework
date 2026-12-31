using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>A change of the surface a shape made, read and checked.</summary>
[Experimental("DRMODEL001")]
internal abstract class Modifier
{
    /// <summary>The least points a row needs; 0 when it does not need rows.</summary>
    public virtual int LeastRowPoints => 0;

    /// <summary>Whether it works on an open sheet alone.</summary>
    public virtual bool NeedsSheet => false;

    /// <summary>The earlier parts it needs.</summary>
    public virtual IReadOnlyList<PartRef> Needs => [];

    public abstract Surface Change(Surface surface, Others others, CancellationToken cancellationToken);
}

/// <summary>A kind of modifier: its page and how it is read.</summary>
[Experimental("DRMODEL001")]
internal sealed record ModifierKind(FormatPage Page, Func<FileNode, Modifier> Read);

/// <summary>Turns a sheet into a wall.</summary>
[Experimental("DRMODEL001")]
internal sealed class ThicknessModifier : Modifier
{
    private static readonly NumberKey By = new(
        "by",
        -1000,
        1000,
        null,
        "How thick, in dots. The skin you described stays outside and the wall grows inwards; below 0 it grows outwards."
    );

    public static readonly ModifierKind Kind = new(
        new FormatPage(
            "thickness",
            "Gives an open sheet a second skin and closes its edges: cloth, a sleeve, a skirt. For a shape with \"lids\": false, an arc, or open lines. What changes the sheet comes before it.",
            [By],
            """
            { "name": "cape", "shape": "loft", "arc": [100, 260], "columns": 16,
              "rows": { "70": [-22, 22, -14, 16], "150": [-34, 34, -16, 30] },
              "modifiers": [{ "kind": "thickness", "by": 1.5 }] }
            """
        )
        {
            Advice =
            [
                "Where the front and the back wall of a flat sleeve come together, keep them further apart than twice the thickness until the edge where they close: nearer, the inner skin of each comes out through the other as a dark crack.",
                "A sash or a belt round a body needs none: a loft with its lids is one closed skin, and costs half the triangles.",
            ],
        },
        node => new ThicknessModifier(node)
    );

    private readonly double _by;

    private ThicknessModifier(FileNode node)
    {
        _by = By.Read(node);
        if (Math.Abs(_by) < 0.01)
            throw By.Need(node).Refuse("a thickness needs at least 0.01 dots");
    }

    public override Surface Change(Surface surface, Others others, CancellationToken cancellationToken) =>
        surface.Thicken(_by, cancellationToken);
}

/// <summary>Makes a second part on the figure's other side.</summary>
[Experimental("DRMODEL001")]
internal sealed class MirrorModifier : Modifier
{
    private static readonly FormatKey NameKey = new(
        "name",
        "a text",
        "The second part's name. When missing, arm.L gives arm.R and the other way round."
    );

    public static readonly ModifierKind Kind = new(
        new FormatPage(
            "mirror",
            "Makes a second part on the figure's other side, a part of its own. It has to be the last modifier.",
            [NameKey],
            """
            { "name": "boot.L", "shape": "loft", "columns": 16, "rows": { "150": [8, 24, -8, 10], "198": [6, 26, -20, 12] },
              "modifiers": [{ "kind": "mirror", "name": "boot.R" }] }
            """
        ),
        node => new MirrorModifier(node)
    );

    private readonly FileNode _node;
    private readonly string? _name;

    private MirrorModifier(FileNode node)
    {
        _node = node;
        _name = NameKey.Find(node)?.String();
    }

    /// <summary>The name of the part the mirror makes of <paramref name="part"/>.</summary>
    public string NameFor(string part)
    {
        if (_name is not null)
            return _name;
        string side = part.Length > 2 ? part[^2..] : "";
        return side switch
        {
            ".L" => part[..^2] + ".R",
            ".R" => part[..^2] + ".L",
            _ => throw _node.Refuse($"'name' is missing: '{part}' ends in neither .L nor .R, so the second part needs a name"),
        };
    }

    /// <summary>The refusal of a mirror where there can be none.</summary>
    public Exception Refuse(string message) => _node.Refuse(message);

    public override Surface Change(Surface surface, Others others, CancellationToken cancellationToken) => surface.Mirror();
}
