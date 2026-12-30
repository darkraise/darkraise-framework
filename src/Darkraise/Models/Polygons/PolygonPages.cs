using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Polygons;

/// <summary>One page of <c>dlender format mesh</c>: its name, what it is about in one line, and its text.</summary>
internal sealed record PolygonPage(string Name, string About, string Text);

/// <summary>The pages of <see cref="PolygonFormat"/>, each a constant of its own.</summary>
[Experimental("DRMODEL001")]
internal static partial class PolygonPages
{
    /// <summary>The file itself, its pictures, and whole jobs.</summary>
    internal static readonly PolygonPage[] About =
    [
        new("file", "a mesh typed by hand: points, materials, layers, marks, nodes, bones, weights and clips", File),
        new("views", "the pictures: from where, how large, in a pose, of the moments of a clip", Views),
        new("heavy", "how to make a finished model lighter, with new pictures", Heavy),
        new("change", "how to change a finished model with bones", Change),
        new("typing", "how to type a clip as poses", Typing),
        new("moving", "how to move a clip from another figure", Moving),
        new("rig", "how to give a figure bones and weights", Rig),
    ];

    /// <summary>A page for each step, under the step's own name.</summary>
    internal static readonly PolygonPage[] Steps =
    [
        new("soften", "rounds the mesh, with edges that stay sharp", Soften),
        new("evenNormals", "evens the normals out over folds and coarse faces", EvenNormals),
        new("shade", "darkens the colours where the mesh stands in its own light", Shade),
        new("reduce", "fewer triangles, where the shape changes least", Reduce),
        new("split", "one thing out of several that stand in a row", Split),
        new("turn", "turns the mesh about the up axis", Turn),
        new("weld", "joins points that lie close together", Weld),
        new("mend", "closes holes, takes fins and inner walls out", Mend),
        new("turnOut", "turns the faces of closed pieces outwards", TurnOut),
        new("keep", "keeps the mesh as it is now, for bake", Keep),
        new("unwrap", "a place for every triangle on one sheet", Unwrap),
        new("bake", "colours and a normal map from a mesh that was kept", Bake),
        new("place", "scales to a height and stands it on the ground", Place),
        new("bones", "drops, merges, renames and adds bones", Bones),
        new("cut", "takes pieces out by their place on the picture", Cut),
        new("pose", "bends the mesh by its bones", Pose),
        new("mark", "marks faces for a later step", Mark),
        new("smooth", "new normals, sharp where faces meet at an angle", Smooth),
        new("backs", "a twin for faces that are seen from behind", Backs),
        new("skeleton", "bones for a two-legged figure, from joints marked on its picture", Skeleton),
        new("weights", "finds which bone moves which point", Weights),
        new("clip", "takes a clip of another file, as it is or moved from another skeleton", Clip),
        new("animate", "a clip typed as a few poses, or one that is here already", Animate),
        new("ground", "puts clips on the ground and holds the feet that stand", Ground),
        new("check", "tells what is wrong with a clip", Check),
    ];
}
