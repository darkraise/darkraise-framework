using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Polygons;

/// <summary>One page of <c>dlender format mesh</c>: its name, what it is about in one line, and its text.</summary>
internal sealed record PolygonPage(string Name, string About, string Text);

/// <summary>The pages of <see cref="PolygonFormat"/>, each a constant of its own.</summary>
[Experimental("DRMODEL001")]
internal static partial class PolygonPages
{
    // The short page: what most files need, then a line for each page, then the orders and an example.
    private const string Beginning = """
        mesh - the file of dlender mesh, in short

        One mesh and what is to be done to it, as JSON, in metres with Z up. The mesh is a finished model or typed by hand; a new
        object made of simple shapes is less work with dlender build, whose parts file dlender format explains.

        dlender format mesh <page> … prints the pages named, several at once: dlender format mesh animate ground check
        dlender format mesh all prints every page, 50 KB; the few that a job needs are enough.

        Keys that most files need; the page file has the others:
          version   1
          model     the path of a GLB, glTF, FBX or OBJ file, from the folder of this file; or in its place points, sizes, corners
                    and materials, typed by hand
          clips     beside model the names of its clips that come along, or ["*"] for all; else they are left out
          steps     [{ "do": "reduce", "triangles": 6000 }, …], done in this order; without any the mesh is written as it is
          views     [{ "name": "side", "turn": 90 }, …], the pictures that --sheet shows in one file and --picture writes one by one
        """;

    private const string Orders = """
        Usual orders of the steps:
          a mesh typed coarsely      soften, evenNormals, shade, reduce
          a model that is too heavy  keep, weld with bare, mend, turnOut, reduce, mend, turnOut, unwrap, bake, place
          a model with bones         bones, pose, mark, soften, reduce, smooth, backs, of these what is needed
          a figure without bones     skeleton, weights, then pose, soften, reduce
          an animation               animate or clip, then ground, then check
        """;

    /// <summary>The short page: a line for each page there is.</summary>
    internal static string Overview =>
        $"""
            {Beginning}

            Pages on the file and on whole jobs; those that begin with "how to" end in a whole example:
            {Lines(About)}

            Pages of the steps:
            {Lines(Steps)}

            {Orders}

            Example, chair.json beside chair.glb; dlender mesh chair.json --fbx new.fbx --colour new-colour.png --picture new.png:
            {PolygonFormat.ModelExample}
            """;

    private static string Lines(PolygonPage[] pages) =>
        string.Join(Environment.NewLine, pages.Select(page => $"  {page.Name, -12} {page.About}"));

    /// <summary>The file itself, its pictures, and whole jobs.</summary>
    internal static readonly PolygonPage[] About =
    [
        new("file", "a mesh typed by hand: points, materials, layers, marks, nodes, bones, weights and clips", File),
        new("named", "names for numbers and texts, sums of them, and chance by a seed", Named),
        new("views", "the pictures: from where, how large, in a pose, of the moments of a clip", Views),
        new("heavy", "how to make a finished model lighter, with new pictures of its look", Heavy),
        new("change", "how to change a finished model that has bones", Change),
        new("typing", "how to type a clip, an animation, as poses: a kick, a walk, with numbers to begin with", Typing),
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
