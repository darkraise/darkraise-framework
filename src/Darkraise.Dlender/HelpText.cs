using System.Globalization;
using Darkraise.Models.Building;
using Darkraise.Models.Polygons;

namespace Darkraise.Dlender;

internal static class HelpText
{
    private const string MeshPage = "mesh";

    public const string All = """
        dlender - builds a figure from its reference pictures and tells how well it fits them

        dlender look <views file> | front=<picture> left=<picture> back=<picture> right=<picture> name@<turn>=<picture>
            Cuts the figure out of each picture and measures it: box, middle, width row by row, colours, whether the
            views agree, and a "views" block to paste into a file.
            --height <metres>    how tall the figure is; gives pictures their scale (1.7)
            --rows <step>        print every so many rows (20)
            --zoom <view>:<left>,<top>,<right>,<bottom>
                                 an enlarged piece with the picture's columns above it, its rows beside it and the dots
                                 from the figure's middle below it; what is no figure is pink; may be given often

        dlender format [<shape, modifier or layer> | views | rig | bones | walk | mesh]
            Explains the parts file: an overview with a whole small figure, or the page of one shape, modifier
            or layer of paint, of the reference pictures (views), of the skeleton (rig), of how a part follows it
            (bones) or of how it walks (walk). Many pages end in what figures made with it have taught: read
            those of hair, strands, line and thickness before the first of such parts. The page mesh explains
            another file, that of dlender mesh.

        dlender build <parts file>
            Makes the figure of a parts file: a GLB, its faults, a picture of it from five sides, and when the file names
            pictures its outlines and the sheet of compare. Counts the round in the folder of --out, keeps its parts file
            in rounds/, and says whether it is better or worse than the best round before that had the same pictures and the
            same things measured. In the answer "number" counts every build in the folder and names its file in rounds/, and
            the verdict names rounds by it; "tries" counts the rounds of the whole figure alone, or with --only those of
            this part. A round is better with no bad edge, then with fewer gates missed, then when all numbers together are nearer to their bars: one that looks
            better may be told worse, so look at the sheets too. The first round with paint, a face or a walk has none to be
            held against, and is told as the first with it. Of a part alone the outlines do not count.
            --only <part>        one part alone, counted by itself and without a bar for the outlines, the colours and, with
                                 --strict, the share of its surface that is copied; it gets no walk, so nothing is said
                                 about that; the face has its bar only when the part covers the face's box. "ok" of a
                                 part is less than "ok" of the figure: build the whole figure too
            --zoom <view>:<left>,<top>,<right>,<bottom>
                                 a piece of the picture and beside it the same piece of the figure, enlarged and in
                                 colour, in columns and rows of the picture; may be given often
            --over <mean>        the bar for the mean of the outlines in percent (95); "ok" needs more than it
            --strict             also: at most 5 % of the triangles from raw points, 300 numbers for the shape of a part, 4000
                                 for the whole file, which are all it holds but those of paint, bones and walk: shapes,
                                 modifiers and guides, and a views block typed into it too, but not one in a file of its
                                 own; of a painted figure at most 5 % of its surface copied (picture, table), and
                                 1000 numbers for paint, bones and walk together. Every number typed counts, and every
                                 key that is one, as the rows and shares of a table are; words and colours do not

        dlender compare <model> --views <views file> | front=<picture> …
            Holds a model (GLB, glTF, OBJ, FBX) against the pictures: the outline of each view, where it is too wide or
            too narrow, faults of the mesh, and a sheet with reference, model and difference. Of a model that has
            colours it also tells how far each part's colour is from the picture's under the same dots; a model of one
            mesh is taken apart into its connected pieces for that (figure#1, figure#2, …). The first clip of a model
            that has one is looked at in 32 moments: torn edges, how far the lowest point is from the ground, and parts
            hidden at rest that come through the part that hides them. walk.png shows eight of them, from the front and
            from its own left side.
            --over <mean>        the bar for the mean of the outlines in percent (95); "ok" needs more than it
            --part <name>        only the parts of this name, without a bar for outlines and colours
            --face <view>:<left>,<top>,<right>,<bottom>
                                 where the face is, from left to right in dots from the figure's middle, what lies to
                                 the left of it in the picture below 0, from top to bottom in rows: every small field of
                                 the picture's face is looked for in the model, so that a face without its eyes is told.
                                 The number is the difference 95 of 100 fields stay under: one eye or a mouth alone can be
                                 missing and it still holds, and in a box with a side under 60 dots both eyes can, so read
                                 "worst" of "face" in the answer and look at the zoom
            --zoom <view>:<left>,<top>,<right>,<bottom>
                                 a piece of the picture and beside it the same piece of the model, enlarged and in
                                 colour, in columns and rows of the picture; may be given often

        dlender mesh <mesh file>
            Works on a mesh that is there already, of any kind and with faces of any size: does the "steps" of the file in
            their order and writes what is asked for. Nothing is counted or judged. The file is JSON: points in metres with
            Z up, faces, materials, UV and colour layers, normals, marks on faces and empty nodes; or it names a finished
            model, a GLB, glTF, FBX or OBJ file.
            steps: soften (rounds the mesh), evenNormals, shade (darkens the colours by rays), reduce (fewer triangles), split
            (one thing out of a row), turn, weld (joins points), mend (closes holes, takes fins), turnOut (faces outwards),
            keep and bake (the look of the mesh as it was, as pictures for what became of it), unwrap (a place for every
            triangle on one sheet), place (height and floor); for a mesh with bones bones (drops, merges, renames and adds
            them), pose (bends the mesh), cut (takes pieces out), mark (marks faces for a later step), smooth (normals by
            angle) and backs (faces seen from behind get a twin); for a two-legged figure without bones skeleton (bones from
            joints marked on a picture that this command drew) and weights (finds which bone moves which point); for clips
            animate (a clip typed as a few poses, or one that is here already, as "use": idle, walk, run, jump, hit, slash,
            thrust or die), clip (one of another file, as it is or moved from another skeleton), ground (soles on the ground,
            standing feet held) and check (what is wrong with it). A view may show moments of a clip.
            dlender format mesh explains every key, how to mark a figure, how to type and move a clip, and shows six whole files.
            --out-mesh <file>    the mesh as a mesh file again, without steps
            --fbx <file>         the mesh with its layers, materials and nodes as FBX, Y up and in metres; one with bones brings
                                 its skeleton under an empty node, the weights, the bind pose and its clips
            --clips <file>       one FBX for each clip, with the skeleton alone, as Unity takes them: guard.fbx gives
                                 guard@walk.fbx for the clip walk
            --humanoid           with --clips: puts a speck of skin at each bone into them, which Unity needs for a Humanoid. Write
                                 each character files of its own, and import them there with that character's avatar (Copy From
                                 Other Avatar): made from the clip's own file, it lifts or sinks the feet a little, and
                                 files of another character by far more
            --glb <file>         the same as GLB, with the pictures of its materials in the file; corners that are alike share a
                                 vertex, and of the colour layers the first alone is written; with bones and clips
            --picture <file>     a PNG of it, seen from above at an angle; or one for each of the file's "views", from any side,
                                 with the view's name behind that of the file
            --colour <file>      the picture of its colours that the step bake makes, a PNG
            --normals <file>     its normal map, a PNG with green up, for tangents as MikkTSpace gives them
            --mask <file>        a PNG, white where the other two hold something
            In the answer "edges" are all its edges, "openEdges" those without exactly two faces, and "inward" is the share of
            the area that looks inwards: the last two are 0 on a mesh that is closed and seen from outside. "notes" tell what
            was left out, such as a picture that the model names and that is not there. A mesh with bones also has "bones", their
            names, and "unweighted", the number of points that none of them moves; after the step bones "carried" is the largest share
            each bone has of a piece. "clips" are its clips with their seconds and frames, and "checks" what the step check
            found in them.

        All but mesh: --out <folder>
                                 where files are written (dlender-out; for look dlender-look). In that of build lie the
                                 newest figure and its sheets, and the rounds with their parts files in rounds/. compare
                                 writes its sheets into dlender-out too: give it a folder of its own when those of the last
                                 build are still wanted

        In the answer of build and compare "gates" are the numbers with their bars, and "notMeasured" says what has no
        number and why: "ok" says nothing about that; "model" there is what could not be read or drawn of a model, such as
        a missing picture. A colour's distance is that of CIELAB: 2 is hardly seen, 100 is
        white from black. "worst" of "colours" lists the parts that add most to it, not all; --only <part> tells those of
        one part, also where others hide it in the figure. compare.png and figure.png show a model in its colours when it
        has any, and compare.grey.png and figure.grey.png beside them its shape. "motion" is what the clip does, its places are those of the figure at
        rest: "poking" is a fault and has a bar, a part hidden at rest that comes out through the part that hides it, as a
        knee does through trousers; "sinking" is none, skin that goes into another part, as at the inside of a bent elbow.
        "specks" are small places where a part comes through another at rest, as the tip of a lock does that went through a
        collar: the part that comes through, the part round it, how large it is seen and from which turn, and where. They
        have no bar, and in hair some are meant: look at each with a zoom of the view whose turn is nearest, and at
        figure.png. A few dots mend one: end the part that comes through earlier, or bring it further under the other or
        out of it. "steps" are the seconds each step took.

        Measures: x in dots from the figure's middle towards its own left, y towards its back, r the picture's row,
        downwards. A turn is how far the viewer has walked round the figure: 0 front, 90 its own left side, 180 back,
        270 its right side.

        The views file, whose keys dlender format views explains:
          { "metresPerDot": 0.0014, "groundRow": 1400, "distance": 8000, "eyeRow": 700,
            "front": { "picture": "front.png", "centre": 400, "turn": 0,
                       "fill": [[[10, 20], [14, 20], [12, 30]]], "cut": [], "leaveOut": [] } }
        fill adds areas to the figure the cut-out missed, cut takes areas away, leaveOut is not compared: polygons of
        [column, row] points. What the model has beyond a picture counts as too wide, unless leaveOut reaches out there; only
        below a picture that ends above groundRow, as a bust does, it does not count down to the ground.

        The answer is JSON. Exit code 0: the work was done, and "ok" says whether every gate holds. 1: a file is wrong.
        2: the arguments are wrong. "errors" says what.
        -1: dlender itself failed. It prints nothing; the error lies in the newest file of %LOCALAPPDATA%/dlender/crashes.
        """;

    private static string MeshPageOf(string name) =>
        PolygonFormat.Names.Contains(name)
            ? PolygonFormat.PageOf(name)
            : throw new ArgumentsException(
                $"the mesh file has no page '{name}'; the nearest is '{Arguments.Nearest(name, [.. PolygonFormat.Names, "all"])}'"
            );

    /// <summary>The text of <c>dlender format</c>: the overview, or the page named.</summary>
    public static string Format(IReadOnlyList<string> names)
    {
        if (names is [MeshPage, ..])
            return names.Skip(1).ToArray() switch
            {
                [] => PolygonFormat.Overview,
                ["all"] => PolygonFormat.Page,
                var pages => string.Join(Environment.NewLine + Environment.NewLine, pages.Select(MeshPageOf)),
            };
        if (names.Count > 1)
            throw new ArgumentsException("dlender format takes one name at a time");
        if (names.Count == 1)
        {
            if (!FigureFormat.Names.Contains(names[0]))
                throw new ArgumentsException(
                    $"there is no page '{names[0]}'; the nearest is '{Arguments.Nearest(names[0], [.. FigureFormat.Names, MeshPage])}'"
                );
            return FigureFormat.Page(names[0]);
        }

        FigureBars bars = FigureBars.Default;
        return FigureFormat.Overview
            + string.Create(
                CultureInfo.InvariantCulture,
                $"""

                "ok" of dlender build needs all of these; the answer gives each with its number:
                  no bad edge, at most {bars.Triangles} triangles, and with pictures a mean of the outlines over {bars.OutlineMean} %
                  (--over <mean> sets another bar);
                  of a painted figure with pictures its colours by part at most {bars.Colours} from the pictures', and where paint
                  says where the face is, the face at most {bars.Face};
                  of a figure that moves no torn edge, its lowest point at most {bars.GroundGap} mm from the ground and at most
                  {bars.PokingPercent} % of its surface come through other parts.
                  With --strict also: at most {bars.RawPercent} % of the triangles from raw points, at most {bars.PartNumbers} numbers
                  for the shape of a part and {bars.FileNumbers} for the whole file without paint, bones and walk; and of a
                  painted figure at most {bars.CopiedPercent} % of the surface copied by the layers picture and table, and
                  {bars.PaintRigNumbers} numbers for paint, bones and walk together.
                  A part alone (--only) has no bar for outlines, colours and what is copied, and no walk.
                dlender format <name> prints the page of a shape, modifier or layer, or of views, rig, bones or walk;
                dlender format mesh that of the mesh file, which dlender mesh takes.
                """
            );
    }
}
