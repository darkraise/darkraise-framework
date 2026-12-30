namespace Darkraise.Models.Polygons;

// Of the pages of a mesh file: the steps for the shape and the look of any mesh.
internal static partial class PolygonPages
{
    internal const string Soften = $$"""
        Step soften: rounds the mesh as Catmull-Clark does. Every face becomes one square for each of its corners, so points
        and faces grow about four times a level. Rims are rounded along themselves, corners of a rim stay.
          do             "soften"
          levels         1 to 3; 1 when missing
          clamp          names of UV layers whose values are held within 0 to 1 afterwards; none when missing
          crease         { "angle": …, "soft": … }, the edges that stay sharp; none when missing

        Keys of crease; angle has to be there:
          angle          0 to 180: edges stay sharp where two faces meet at more degrees than this; those of a flat sheet
                         meet at 0, those of a cube at 90
          soft           { "a mark": 0.25, … }: edges of which a face on either side has the mark are only so sharp, from 0,
                         not at all, to 1, for ever: 0.25 rounds a little less than 0. Of two marks the softer counts

        Usual order: soften, evenNormals, shade, reduce. soften takes in only the shape: normals that were typed are lost.

        Example, a whole file; dlender mesh gutter.json --fbx gutter.fbx --picture gutter.png:
        {{PolygonFormat.Example}}
        """;

    internal const string EvenNormals = """
        Step evenNormals: evens the normals out, so that folds and coarse faces shade as one gently bent surface.
          do             "evenNormals"
          passes         1 to 100, how often each normal takes in its neighbours'; 2 when missing
          materials      names of the materials whose faces take part; all when missing
          rounded        true or false, see below; false when missing

        rounded does it as modelling programs do: evenNormals then keeps the normals in 16 bits, and shade reckons the
        points' normals in single precision and often leaves a card with front and back on the same points dark in the open.
        Leave it out, but where a file has to be, ray by ray, the one such a program made before.
        """;

    internal const string Shade = """
        Step shade: darkens red, green and blue of the first layer of colours where the mesh stands in its own light; the
        fourth number stays. It needs a layer of colours.
          do             "shade"
          rays           1 to 1024, how many leave each corner; 32 when missing
          distance       how far a ray looks, in metres; what is farther away casts no shade. It has to be there
          least          0 to 1, the darkest a colour gets; 0 when missing
          rounded        true or false, only to match a file that a modelling program made: the page evenNormals tells
                         what it does; false when missing
        """;

    internal const string Reduce = """
        Step reduce: takes the mesh down to fewer triangles, always where its shape changes least. Rims and seams move only
        along themselves, and loose pieces are left out whole where others of their material lie close by.
          do             "reduce"
          triangles      the most it may have; when the mesh cannot get so small without a fault, "notes" of the answer
                         says how far it got
          share          in place of triangles, over 0 to 1: the share of its triangles that stays. One of the two has to be there
          only           a mark: only its faces get fewer, and triangles and share count them alone. The other faces and
                         all their points stay as they are, those on the border too, so no gap opens there
          but            a mark whose faces stay, in the same way
        """;

    internal const string Split = """
        Step split: takes one thing out of a mesh in which several stand in a row on the ground, in any direction. The row is
        cut at its widest gaps; pieces of 16 faces or fewer go with the nearest thing.
          do             "split"
          parts          1 to 64, how many things stand there. It has to be there
          part           which one stays, from 0, counted towards growing x, or y where the row runs more along y. It has
                         to be there
        """;

    internal const string Turn = """
        Step turn: turns the mesh about the up axis, with its nodes.
          do             "turn"
          degrees        -360 to 360, against the clock seen from above. It has to be there
        """;

    internal const string Weld = """
        Step weld: joins points that lie close together. Faces that fall together go, and so does the second of two faces
        on the same points. Seams of the UV layers stay. Points that become one go with the bones as they did on the mean.
          do             "weld"
          share          0, or 0.000001 to 0.1: how close, as a share of the mesh's longest side; 0 when missing, which
                         joins only points on one place
          bare           true or false: whether only the shape and the bones stay, without UVs, colours, normals and
                         materials; false when missing
          middle         true or false: whether points that become one go to the middle of their places, not all to the
                         first of them; false when missing
        """;

    internal const string Mend = """
        Step mend: makes the mesh whole. It joins points as weld does, closes small holes, takes fins and walls inside that
        hang at an edge of more than two faces, gives surfaces that only touch points of their own, and takes loose scraps.
        The faces come back as triangles, and none that stays is turned over. What a hole is closed with has the UVs,
        colours and material of its rim. The outline of an open sheet is no hole.
          do             "mend"
          share          as in weld, how close points are that are joined; 0.0005 when missing
          hole           0 to 64, the most edges round a hole that is closed; 32 when missing
          piece          pieces of so many triangles or fewer go when they end in the open; 16 when missing
        """;

    internal const string TurnOut = """
        Step turnOut: turns the faces of every closed piece outwards; the wall of a hollow goes on looking into it. An open
        piece has no outside: its faces agree with each other, on the side that most of it had.
          do             "turnOut"
        """;

    internal const string Keep = """
        Step keep: keeps the mesh as it is now for a later step; the mesh itself goes on unchanged. Up to 4 are kept.
          do             "keep"
          as             the name it is kept under. It has to be there
        """;

    internal const string Unwrap = """
        Step unwrap: lays the mesh out on one square sheet, so that a picture can be made for it. It becomes triangles with
        one UV layer, UVMap, on which none lies on another; the layers it had go, and the pictures on them.
          do             "unwrap"
          size           64 to 8192, a multiple of 4: the side of the sheet in texels. It has to be there. Pieces lie 8
                         texels apart at least; 4 when a surface in many crumbs would else leave most of the sheet to gaps
        """;

    internal const string Bake = """
        Step bake: makes a picture of the colours and a normal map for the mesh from one that was kept, such as itself before
        it was reduced. Both have to lie on the same place. How metallic the other is does not count. The normal map is for
        tangents as MikkTSpace gives them, green points up the picture. A mesh without normals gets the other's, with an
        edge where that has one. Colours of the other's points, its first colour layer, are in the picture too, so the mesh
        loses its own colour layers. The pictures its faces use may have 268435456 pixels together. --colour, --normals and
        --mask write the pictures.
          do             "bake"
          from           the name the other mesh is kept under. It has to be there
          size           1 to 8192, the side of the pictures in texels. It has to be there
          margin         0 to 64, the texels round each piece that are filled as its rim is; 8 when missing
          out            0 to 1, how far outside the mesh the look at the other begins, as a share of the mesh's longest
                         side; 0.013 when missing
          in             0 to 1, how far inside it ends; 0.02 when missing. Where nothing is met, the nearest place counts
        """;

    internal const string Place = """
        Step place: scales the mesh to a height and stands it on the floor, its middle over 0, 0; its nodes go with it.
          do             "place"
          height         0.000001 to 1000000, the height in metres. It has to be there. A flat mesh is refused
        """;
}
