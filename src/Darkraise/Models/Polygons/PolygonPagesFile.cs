namespace Darkraise.Models.Polygons;

// Of the pages of a mesh file: the file typed by hand, and its views.
internal static partial class PolygonPages
{
    internal const string Named = $$"""
        named - names for numbers and texts, at the top of the file

        One change then moves everything that hangs on it. Elsewhere in the file a text that begins with = is worked out before
        the mesh is made, and counts as the number typed there: "points": ["=-wide/2", 0, "=high+0.02"]. A key that is a number
        may be one too. A name for a text stands alone, as in "name": "=what". A file without named has no sums, and a row in
        base64 none either.

          "named": { "wide": 0.2, "half": "=wide/2", "what": "clay", "seed": 4, "lean": "=any(-0.02, 0.02)" }

        A name has 1 to 40 letters a to z, digits and _, no digit first; up to 256 of them. Each stands for a number, a text of
        up to 200 characters, or a sum of the names before it.

        A sum, up to 200 characters:
          + - * /        numbers and names, * and / before + and -; a minus may stand first, as in "=-wide"
          ( )            brackets, up to 16 in each other
          any(a, b)      in named alone: a number between the two, by the seed and the name it is for. The same seed gives the
                         same number on every computer, and another name added moves no other one's

        seed is a whole number, 0 to 1000000, and always there: 1 when it is not named. Chance starts from it.

        dlender mesh wedge.json --set wide=0.3 --set seed=5 takes other values for these names and leaves the file as it is.
        Several in one call: --variant low:wide=0.3 --variant broad:wide=0.9,grey=0.2, or --seeds 1-8 for eight draws of
        chance; with --glb wedge.glb --sheet all.png that gives wedge-low.glb and so on, and one picture of all.

        Example, wedge.json, whose slope is a little steeper or flatter with each seed; dlender mesh wedge.json --glb wedge.glb:
        {{PolygonFormat.NamedExample}}
        """;

    internal const string File = """
        mesh - the file of dlender mesh

        One mesh of any kind and what is to be done to it, as JSON. Metres, Z up; faces have three corners or more. A row
        of numbers (points, sizes, corners, faceMaterials, values, normals, faces, bones of weights) is a list, or a text:
        base64 of little-endian values of 32 bits, whole numbers for sizes, corners, faceMaterials, faces and bones and single
        precision for the others. A script should write base64: it is quick, and nothing is rounded.

        Instead of its points the file may name a finished model, which is opened and changed.

        Keys of the file; version and either model or points, sizes, corners and materials have to be there:
          version        1
          name           a text; when missing the name of the model's file, or "mesh"
          named          { "wide": 0.2, "half": "=wide/2", … }: names for numbers and texts. Elsewhere a text that begins with =
                         is a sum of them; the page named explains it, and chance
          model          the path of a GLB, glTF, FBX or OBJ file of up to 256 MB and 1,000,000 corners: from the folder of
                         this file, or a whole one on this computer; one of the network is refused. All its meshes become
                         one mesh, with their materials and pictures, and with the bones that bend them. The keys from
                         points to weights are then left out
          apart          true or false: whether every vertex of the model stays a point of its own until a step joins them. A
                         model's vertices lie apart along the borders of its pictures, so that its pieces are then those of
                         the pictures and not of the shape; false when missing, and points on one place are one
          bound          true or false: whether a model with bones stands as its skin was bound to them, and not as its file shows
                         it, which may be in the middle of a movement; false when missing
          leave          names of meshes of the model, or of their nodes, that stay out; none when missing
          points         three numbers a point: x, y, z
          sizes          the number of corners of each face
          corners        the point of each corner, face after face, counter-clockwise seen from outside
          materials      [{ "name": …, "colour": … }, …], one at least
          faceMaterials  for each face the number of its material, from 0; all have the first when missing
          uvs            [{ "name": …, "values": … }, …], up to 8 layers; two numbers a corner, 0, 0 is the lower left
          colours        [{ "name": …, "values": … }, …], up to 4 layers; four numbers a corner: linear red, green and blue,
                         and a fourth for what you like
          normals        three numbers a corner; when missing the FBX gets one a point from its faces, and none where front
                         and back stand on the same points: the step evenNormals gives those each their own
          marks          [{ "name": …, "faces": … }, …]: names for groups of faces, which go with their faces through every
                         step and into --out-mesh, but not into the FBX
          nodes          [{ "name": …, "place": …, … }, …]: empty nodes, such as sockets; children of the mesh in the FBX
          bones          [{ "name": …, "place": …, … }, …], up to 512: the skeleton that bends the mesh, at rest
          armature       the name of the empty node above the bones, by which clips may find them; Armature when missing
          weights        { "bones": …, "values": … }: which bones each point goes with; none when missing
          clips          what the bones do over time. Beside model the names of its clips that come along, or ["*"] for all;
                         none when missing, and "notes" of the answer then tell which there are. Without model
                         [{ "name": …, "rate": …, "frames": …, "bones": … }, …]; up to 64
          steps          [{ "do": …, … }, …], up to 64, done in this order; without any the mesh is written as it is
          pictures       { "colour": …, "normals": … }: the paths of pictures to put on the mesh before the steps, when it
                         has a UV layer and its materials name none, as an FBX does whose pictures lie beside it
          views          [{ "name": …, … }, …], up to 16 pictures that --picture writes in place of its one

        Keys of a material:
          name           a text, no two the same
          colour         [red, green, blue], linear, 0 to 1; light grey when missing

        Keys of a layer:
          name           a text, no two the same
          values         the numbers of all corners, in the order of corners

        Keys of a mark:
          name           a text, no two the same
          faces          the numbers of its faces, from 0

        Keys of a node:
          name           a text, no two the same
          place          [x, y, z]
          turn           [x, y, z, w], a quaternion of length 1; not turned when missing
          scale          a number above 0; 1 when missing

        Keys of a bone, both place and turn against the mesh and not against the bone it hangs on:
          name           a text, no two the same
          parent         the name of the bone it hangs on, which may stand after it; on none when missing
          place          [x, y, z], where its joint is
          turn           [x, y, z, w], a quaternion of length 1 that takes the bone's own axes to where they point; most
                         programs lay a bone along its own y. When missing its axes are those of the mesh

        Keys of weights:
          bones          four numbers a point: the bones it goes with, by their place in the list of bones, from 0
          values         four numbers a point, in the same order: how much it goes with each, 0 to 1 and 1 together, or four
                         times 0 for a point that no bone moves

        Keys of a clip; name, rate and frames have to be there:
          name           a text, no two the same
          rate           how many frames a second it has, 0.001 to 1000
          frames         how many it has, 1 to 36000; the first is at 0 seconds
          bones          { "a bone": { "turns": …, "places": …, … }, … }: the bones that move by themselves; any other goes
                         along with the one it hangs on. All clips together hold up to 4,000,000 bones in a frame

        Keys of a bone in a clip, all against the mesh as those of a bone at rest are; turns and places have to be there:
          turns          four numbers a frame: x, y, z, w
          places         three numbers a frame: where its joint is
          scales         three numbers a frame: how large it is along its own axes, 1 being its size at rest; it keeps that
                         when missing

        Keys of pictures; one at least:
          colour         the path of the picture of its colours, which take the place of the materials' own
          normals        the path of its normal map, green up
        """;

    internal const string Views = """
        dlender mesh <file> --sheet all.png shows all views, and all moments of each, in one picture, in their order and numbered, and
        "sheet" in the answer tells what each number is. That is the quickest way to look at a clip or at a thing from many
        sides. 9 of the usual size go on a sheet, 16 of 470, 25 of 370; more go on all-2.png and so on. --picture writes each
        as a file of its own.

        Keys of a view:
          name           letters, digits, - and _, no two the same: --picture chair.png writes chair-<name>.png
          turn           -360 to 360, how far the viewer has walked round the mesh in degrees: 0, when missing, stands before
                         it at -y and looks along y, 90 stands at x: the left side of a figure that looks along -y, and
                         270 its right
          up             -90 to 90, how far up the viewer has climbed in degrees; 0 when missing
          size           16 to 8192, the side of the picture in dots; 512 when missing. At most 1900 for --sheet
          light          "lit", or "flat" for the colours as they are; lit when missing
          parallel       true or false: whether what is far looks as large as what is near; false when missing
          ground         "light" for light grey, or "clear"; light when missing
          fit            what fills the picture: "sphere", round the mesh's box, so that it has one size from every side, or
                         "front", the greater of the width and height of the box; sphere when missing
          room           1 to 10, how much larger the picture is than that; 1.05 when missing
          pose           { "bone": ["z", 40], … }: the bones turned for this picture alone, as by turn of the step pose; not
                         at all when missing. The poses of all views and of backs together are up to 64
          clip           the name of a clip, as the mesh has it after all steps, in place of pose: the figure is shown in moments of it
          moments        [0, 0.1, …], the seconds of the clip that are shown, each in a picture of its own: --picture chair.png
                         writes chair-<name>-0.png, chair-<name>-1.png and so on. All are seen from one place, from which the figure
                         fits the picture in every one of them; with on the viewer follows those bones. Up to 1024 in a file. In place
                         of a second also { "at": 0.1, … }, a moment with a viewer of its own
          backs          true or false: whether a face is drawn from behind too; false shows the holes that a game shows
                         which leaves backs out. True when missing
          on             names of bones: what goes with them and with all that hang on them fills the picture, as it lies in
                         the pose; everything when missing
          box            [[0, 0, 0.8], [1, 1, 1]] in place of on: two corners of the part that fills the picture, in shares of
                         the mesh's box at rest, whatever the pose; -1 to 2, so that it may reach beyond
          bones          true or false: whether the bones are drawn over the picture, though they lie inside: a dot for each
                         joint and a line to the bones that hang on it, blue on the figure's left, orange on its right,
                         green between; false when missing

        Keys of a moment; the viewer looks there and not where the view says:
          at             the second of the clip
          centre         [x, y, z], the place in the middle of the picture
          turn           as that of the view, which it has when missing
          up             as that of the view, which it has when missing
          across         how many metres the picture is wide there
        """;
}
