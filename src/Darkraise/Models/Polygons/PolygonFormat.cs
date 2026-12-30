using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Polygons;

/// <summary>The mesh file explained: every key <see cref="PolygonMeshFile"/> reads, and a whole small file.</summary>
[Experimental("DRMODEL001")]
public static class PolygonFormat
{
    // The reader allows exactly these keys, and a test asks for each of them in the page.
    internal static readonly string[] FileKeys =
    [
        "version",
        "name",
        "model",
        "apart",
        "bound",
        "leave",
        "points",
        "sizes",
        "corners",
        "materials",
        "faceMaterials",
        "uvs",
        "colours",
        "normals",
        "marks",
        "nodes",
        "bones",
        "armature",
        "weights",
        "clips",
        "steps",
        "pictures",
        "views",
    ];

    // What a file that opens a model leaves to it.
    internal static readonly string[] ShapeKeys =
    [
        "points",
        "sizes",
        "corners",
        "materials",
        "faceMaterials",
        "uvs",
        "colours",
        "normals",
        "marks",
        "nodes",
        "bones",
        "armature",
        "weights",
    ];

    // What only a file that opens a model has.
    internal static readonly string[] ModelKeys = ["apart", "bound", "leave"];
    internal static readonly string[] MaterialKeys = ["name", "colour"];
    internal static readonly string[] LayerKeys = ["name", "values"];
    internal static readonly string[] MarkKeys = ["name", "faces"];
    internal static readonly string[] NodeKeys = ["name", "place", "turn", "scale"];
    internal static readonly string[] BoneKeys = ["name", "parent", "place", "turn"];
    internal static readonly string[] WeightKeys = ["bones", "values"];
    internal static readonly string[] ClipKeys = ["name", "rate", "frames", "bones"];
    internal static readonly string[] MotionKeys = ["turns", "places", "scales"];
    internal static readonly string[] PictureKeys = ["colour", "normals"];
    internal static readonly string[] ViewKeys =
    [
        "name",
        "turn",
        "up",
        "size",
        "light",
        "parallel",
        "ground",
        "fit",
        "room",
        "pose",
        "clip",
        "moments",
        "backs",
        "on",
        "box",
        "bones",
    ];
    internal static readonly string[] MomentKeys = ["at", "centre", "turn", "up", "across"];
    internal static readonly string[] SoftenKeys = ["do", "levels", "clamp", "crease"];
    internal static readonly string[] CreaseKeys = ["angle", "soft"];
    internal static readonly string[] EvenNormalsKeys = ["do", "passes", "materials", "rounded"];
    internal static readonly string[] ShadeKeys = ["do", "rays", "distance", "least", "rounded"];
    internal static readonly string[] ReduceKeys = ["do", "triangles", "share", "only", "but"];
    internal static readonly string[] TurnKeys = ["do", "degrees"];
    internal static readonly string[] PlaceKeys = ["do", "height"];
    internal static readonly string[] WeldKeys = ["do", "share", "bare", "middle"];
    internal static readonly string[] SplitKeys = ["do", "parts", "part"];
    internal static readonly string[] MendKeys = ["do", "share", "hole", "piece"];
    internal static readonly string[] TurnOutKeys = ["do"];
    internal static readonly string[] KeepKeys = ["do", "as"];
    internal static readonly string[] UnwrapKeys = ["do", "size"];
    internal static readonly string[] BakeKeys = ["do", "from", "size", "margin", "out", "in"];
    internal static readonly string[] BonesKeys = ["do", "drop", "share", "merge", "rename", "parent", "add"];
    internal static readonly string[] NewBoneKeys = ["name", "parent", "at", "turn"];
    internal static readonly string[] CutKeys = ["do", "rects"];
    internal static readonly string[] PoseKeys = ["do", "aim", "turn", "rest"];
    internal static readonly string[] AimKeys = ["with", "to"];
    internal static readonly string[] SmoothKeys = ["do", "angle", "over"];
    internal static readonly string[] BacksKeys = ["do", "offset", "rays", "reach", "poses"];
    internal static readonly string[] SkeletonKeys = ["do", "view", "marks"];
    internal static readonly string[] WeighingKeys = ["do", "bones"];
    internal static readonly string[] ClipStepKeys = ["do", "from", "clip", "as", "way", "span", "loop", "grip", "bones"];
    internal static readonly string[] AnimateKeys = ["do", "as", "use", "seconds", "loop", "mirror", "keys", "bones"];
    internal static readonly string[] TypedClipKeys = ["seconds", "loop", "mirror", "keys"];
    internal static readonly string[] TypedKeys = ["at", "hips", "turn", "aim", "feet", "grip"];
    internal static readonly string[] PoseFootKeys = ["at", "pitch", "under"];
    internal static readonly string[] GroundKeys = ["do", "clips", "hold", "speed", "lies", "stands", "bones"];
    internal static readonly string[] CheckKeys = ["do", "clip", "speed"];
    internal static readonly string[] MarkingKeys = ["do", "as", "bones", "below", "by", "materials", "rects", "without"];

    /// <summary>A whole mesh file: a gutter of two squares, which is rounded, shaded and taken down to eight triangles.</summary>
    public const string Example = """
        {
          "version": 1,
          "name": "gutter",
          "points": [-0.1,0,0.1, 0,0,0, 0.1,0,0.1, -0.1,0.2,0.1, 0,0.2,0, 0.1,0.2,0.1],
          "sizes": [4, 4],
          "corners": [0,1,4,3, 1,2,5,4],
          "materials": [{ "name": "tin", "colour": [0.5, 0.52, 0.55] }],
          "uvs": [{ "name": "UVMap", "values": [0,0, 0.5,0, 0.5,1, 0,1, 0.5,0, 1,0, 1,1, 0.5,1] }],
          "colours": [{ "name": "Shade", "values": [1,1,1,1, 1,1,1,1, 1,1,1,1, 1,1,1,1, 1,1,1,1, 1,1,1,1, 1,1,1,1, 1,1,1,1] }],
          "nodes": [{ "name": "spout", "place": [0, 0, 0] }],
          "steps": [
            { "do": "soften", "levels": 1, "clamp": ["UVMap"] },
            { "do": "evenNormals", "passes": 2 },
            { "do": "shade", "rays": 32, "distance": 0.3, "least": 0.4 },
            { "do": "reduce", "triangles": 8 }
          ]
        }
        """;

    /// <summary>
    /// A whole mesh file for a finished model, <c>chair.glb</c> beside it: the chair with at most 6,000 triangles, closed, seen
    /// from outside and 0.9 metres high, with new pictures that hold the look it had.
    /// </summary>
    public const string ModelExample = """
        {
          "version": 1,
          "model": "chair.glb",
          "steps": [
            { "do": "keep", "as": "source" },
            { "do": "weld", "share": 0.0005, "bare": true },
            { "do": "mend" },
            { "do": "turnOut" },
            { "do": "reduce", "triangles": 6000 },
            { "do": "mend" },
            { "do": "turnOut" },
            { "do": "unwrap", "size": 512 },
            { "do": "bake", "from": "source", "size": 512 },
            { "do": "place", "height": 0.9 }
          ],
          "views": [{ "name": "front" }, { "name": "side", "turn": 90, "up": 20 }]
        }
        """;

    /// <summary>
    /// A whole mesh file for a finished model with bones, <c>guard.glb</c> beside it: a cape and a sword gone, a bone renamed and
    /// one added, the arms out, rounded with its edges kept, lighter but for the head, and with backs where one is seen.
    /// </summary>
    public const string GuardExample = """
        {
          "version": 1,
          "model": "guard.glb",
          "leave": ["Sword"],
          "steps": [
            { "do": "bones", "drop": ["Cape"], "rename": { "Bip Head": "Head" },
              "add": [{ "name": "LeftHandSocket", "parent": "LeftHand", "at": [0.36, 0, 0.9] }] },
            { "do": "pose", "rest": true, "aim": {
              "LeftArm": { "with": ["LeftForeArm"], "to": [1, 0, 0] }, "LeftForeArm": { "with": ["LeftHand"], "to": [1, 0, 0] },
              "RightArm": { "with": ["RightForeArm"], "to": [-1, 0, 0] }, "RightForeArm": { "with": ["RightHand"], "to": [-1, 0, 0] } } },
            { "do": "mark", "as": "head", "bones": ["Head"], "below": true },
            { "do": "soften", "levels": 1, "crease": { "angle": 55, "soft": { "head": 0.25 } } },
            { "do": "reduce", "share": 0.5, "but": "head" },
            { "do": "smooth", "angle": 50, "over": { "head": "both" } },
            { "do": "backs", "offset": 0.0015, "poses": [{}, { "Head": ["z", 40] }] }
          ],
          "views": [
            { "name": "front" },
            { "name": "nod", "turn": 40, "on": ["Head"], "pose": { "Head": ["x", 25] }, "backs": false }
          ]
        }
        """;

    /// <summary>
    /// A whole mesh file that gives a figure without bones, <c>figure.glb</c> beside it, a skeleton and weights: its left side
    /// marked on a picture of its front, two fingers on one of the hand from above.
    /// </summary>
    public const string RigExample = """
        {
          "version": 1,
          "model": "figure.glb",
          "views": [
            { "name": "front", "size": 1000, "parallel": true, "fit": "front" },
            { "name": "hand", "size": 1000, "parallel": true, "up": 90, "fit": "front", "box": [[0.88, 0, 0.7], [1, 1, 0.8]], "room": 1 },
            { "name": "bones", "size": 1000, "bones": true },
            { "name": "bent", "turn": 30, "pose": { "LeftArm": ["y", 60], "LeftForeArm": ["y", 40], "RightUpLeg": ["x", -60], "RightLeg": ["x", 70] } }
          ],
          "steps": [
            { "do": "skeleton", "view": "front", "marks": {
              "neck": [500, 205], "head": [500, 157], "LeftShoulder": [605, 262], "LeftElbow": [738, 262], "LeftWrist": [871, 262],
              "LeftHip": [548, 571], "LeftKnee": [552, 748], "LeftAnkle": [557, 910], "LeftToe": [557, 957] } },
            { "do": "skeleton", "view": "hand", "marks": {
              "LeftIndexKnuckle": [482, 733], "LeftIndexTip": [976, 733], "LeftPinkyKnuckle": [482, 288], "LeftPinkyTip": [976, 288] } },
            { "do": "weights" }
          ]
        }
        """;

    /// <summary>
    /// A clip typed as poses, from the stand to the farthest point and back, put on the ground, checked and drawn: a figure that
    /// dodges to its left.
    /// </summary>
    public const string TypedExample = """
        {
          "version": 1,
          "model": "guard.glb",
          "steps": [
            { "do": "animate", "as": "dodge", "seconds": 1, "keys": [
              { "at": 0, "hips": [0, 0, -0.08], "turn": { "Hips": [0, 0, 0], "spine": [6, 0, 0], "Head": [-4, 0, 0] },
                "aim": { "LeftArm": [0.45, -0.3, -0.85], "LeftForeArm": [-0.1, -0.9, 0.4], "RightArm": [-0.45, -0.3, -0.85], "RightForeArm": [0.1, -0.9, 0.4] },
                "feet": { "Left": { "at": [0.08, -0.12, 0] }, "Right": { "at": [-0.08, 0.12, 0] } }, "grip": { "Left": 0.6, "Right": 0.6 } },
              { "at": 0.18, "feet": { "Left": { "at": [0.08, -0.12, 0] }, "Right": { "at": [-0.08, 0.12, 0] } } },
              { "at": 0.24, "feet": { "Left": { "at": [0.08, -0.12, 0.07] }, "Right": { "at": [-0.08, 0.12, 0] } } },
              { "at": 0.34, "feet": { "Left": { "at": [0.4, -0.12, 0.07] }, "Right": { "at": [-0.08, 0.12, 0] } } },
              { "at": 0.4, "hips": [0.24, 0, -0.26], "turn": { "Hips": [8, 6, 0], "spine": [14, 14, 0], "Head": [-14, -10, 0] },
                "feet": { "Left": { "at": [0.4, -0.12, 0] }, "Right": { "at": [-0.08, 0.12, 0] } } },
              { "at": 0.55, "hips": [0.24, 0, -0.26], "feet": { "Left": { "at": [0.4, -0.12, 0] }, "Right": { "at": [-0.08, 0.12, 0] } } },
              { "at": 0.61, "feet": { "Left": { "at": [0.4, -0.12, 0.07] }, "Right": { "at": [-0.08, 0.12, 0] } } },
              { "at": 0.72, "feet": { "Left": { "at": [0.08, -0.12, 0.07] }, "Right": { "at": [-0.08, 0.12, 0] } } },
              { "at": 0.78, "feet": { "Left": { "at": [0.08, -0.12, 0] }, "Right": { "at": [-0.08, 0.12, 0] } } },
              { "at": 1, "hips": [0, 0, -0.08], "turn": { "Hips": [0, 0, 0], "spine": [6, 0, 0], "Head": [-4, 0, 0] },
                "aim": { "LeftArm": [0.45, -0.3, -0.85], "LeftForeArm": [-0.1, -0.9, 0.4], "RightArm": [-0.45, -0.3, -0.85], "RightForeArm": [0.1, -0.9, 0.4] },
                "feet": { "Left": { "at": [0.08, -0.12, 0] }, "Right": { "at": [-0.08, 0.12, 0] } }, "grip": { "Left": 0.6, "Right": 0.6 } } ] },
            { "do": "ground", "clips": ["dodge"], "hold": ["Left", "Right"] },
            { "do": "check", "clip": "dodge" }
          ],
          "views": [
            { "name": "front", "size": 256, "parallel": true, "clip": "dodge", "moments": [0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1] },
            { "name": "side", "turn": 90, "size": 256, "parallel": true, "clip": "dodge", "moments": [0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1] }
          ]
        }
        """;

    /// <summary>A clip of another file moved onto a figure, and one that is typed already.</summary>
    public const string MovedExample = """
        {
          "version": 1,
          "model": "guard.glb",
          "steps": [
            { "do": "clip", "from": "library.glb", "clip": "Jog", "as": "jog", "way": "moved", "loop": true },
            { "do": "ground", "clips": ["jog"], "hold": ["Left", "Right"], "speed": 2.4 },
            { "do": "check", "clip": "jog", "speed": 2.4 },
            { "do": "animate", "use": "slash", "as": "slash" },
            { "do": "ground", "clips": ["slash"], "hold": ["Left", "Right"] },
            { "do": "check", "clip": "slash" }
          ],
          "views": [{ "name": "jog", "turn": 90, "size": 256, "parallel": true, "clip": "jog", "moments": [0, 0.1, 0.2, 0.3, 0.4, 0.5] }]
        }
        """;

    /// <summary>
    /// The page of <c>dlender format mesh</c>: what a mesh file is, its keys with their ranges, <see cref="Example"/>,
    /// <see cref="ModelExample"/>, <see cref="GuardExample"/>, <see cref="RigExample"/>,
    /// <see cref="TypedExample"/> and <see cref="MovedExample"/>.
    /// </summary>
    public const string Page = $$"""
        mesh - the file of dlender mesh

        One mesh of any kind and what is to be done to it, as JSON. Metres, Z up; faces have three corners or more. A row
        of numbers (points, sizes, corners, faceMaterials, values, normals, faces, bones of weights) is a list, or a text:
        base64 of little-endian values of 32 bits, whole numbers for sizes, corners, faceMaterials, faces and bones and single
        precision for the others. A script should write base64: it is quick, and nothing is rounded.

        Instead of its points the file may name a finished model, which is opened and changed.

        Keys of the file; version and either model or points, sizes, corners and materials have to be there:
          version        1
          name           a text; when missing the name of the model's file, or "mesh"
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

        Keys of a view:
          name           letters, digits, - and _, no two the same: --picture chair.png writes chair-<name>.png
          turn           -360 to 360, how far the viewer has walked round the mesh in degrees: 0, when missing, stands before
                         it at -y and looks along y, 90 stands at x
          up             -90 to 90, how far up the viewer has climbed in degrees; 0 when missing
          size           16 to 8192, the side of the picture in dots; 512 when missing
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

        Step evenNormals: evens the normals out, so that folds and coarse faces shade as one gently bent surface.
          do             "evenNormals"
          passes         1 to 100, how often each normal takes in its neighbours'; 2 when missing
          materials      names of the materials whose faces take part; all when missing
          rounded        true or false, see below; false when missing

        Step shade: darkens red, green and blue of the first layer of colours where the mesh stands in its own light; the
        fourth number stays. It needs a layer of colours.
          do             "shade"
          rays           1 to 1024, how many leave each corner; 32 when missing
          distance       how far a ray looks, in metres; what is farther away casts no shade. It has to be there
          least          0 to 1, the darkest a colour gets; 0 when missing
          rounded        true or false, see below; false when missing

        Step reduce: takes the mesh down to fewer triangles, always where its shape changes least. Rims and seams move only
        along themselves, and loose pieces are left out whole where others of their material lie close by.
          do             "reduce"
          triangles      the most it may have; when the mesh cannot get so small without a fault, "notes" of the answer
                         says how far it got
          share          in place of triangles, over 0 to 1: the share of its triangles that stays. One of the two has to be there
          only           a mark: only its faces get fewer, and triangles and share count them alone. The other faces and
                         all their points stay as they are, those on the border too, so no gap opens there
          but            a mark whose faces stay, in the same way

        Step split: takes one thing out of a mesh in which several stand in a row on the ground, in any direction. The row is
        cut at its widest gaps; pieces of 16 faces or fewer go with the nearest thing.
          do             "split"
          parts          1 to 64, how many things stand there. It has to be there
          part           which one stays, from 0, counted towards growing x, or y where the row runs more along y. It has
                         to be there

        Step turn: turns the mesh about the up axis, with its nodes.
          do             "turn"
          degrees        -360 to 360, against the clock seen from above. It has to be there

        Step weld: joins points that lie close together. Faces that fall together go, and so does the second of two faces
        on the same points. Seams of the UV layers stay. Points that become one go with the bones as they did on the mean.
          do             "weld"
          share          0, or 0.000001 to 0.1: how close, as a share of the mesh's longest side; 0 when missing, which
                         joins only points on one place
          bare           true or false: whether only the shape and the bones stay, without UVs, colours, normals and
                         materials; false when missing
          middle         true or false: whether points that become one go to the middle of their places, not all to the
                         first of them; false when missing

        Step mend: makes the mesh whole. It joins points as weld does, closes small holes, takes fins and walls inside that
        hang at an edge of more than two faces, gives surfaces that only touch points of their own, and takes loose scraps.
        The faces come back as triangles, and none that stays is turned over. What a hole is closed with has the UVs,
        colours and material of its rim. The outline of an open sheet is no hole.
          do             "mend"
          share          as in weld; 0.0005 when missing
          hole           0 to 64, the most edges round a hole that is closed; 32 when missing
          piece          pieces of so many triangles or fewer go when they end in the open; 16 when missing

        Step turnOut: turns the faces of every closed piece outwards; the wall of a hollow goes on looking into it. An open
        piece has no outside: its faces agree with each other, on the side that most of it had.
          do             "turnOut"

        Step keep: keeps the mesh as it is now for a later step; the mesh itself goes on unchanged. Up to 4 are kept.
          do             "keep"
          as             the name it is kept under. It has to be there

        Step unwrap: lays the mesh out on one square sheet, so that a picture can be made for it. It becomes triangles with
        one UV layer, UVMap, on which none lies on another; the layers it had go, and the pictures on them.
          do             "unwrap"
          size           64 to 8192, a multiple of 4: the side of the sheet in texels. It has to be there. Pieces lie 8
                         texels apart at least; 4 when a surface in many crumbs would else leave most of the sheet to gaps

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

        Step place: scales the mesh to a height and stands it on the floor, its middle over 0, 0; its nodes go with it.
          do             "place"
          height         0.000001 to 1000000, the height in metres. It has to be there. A flat mesh is refused

        Step bones: changes the bones, in the order of the keys here, so that each knows the names the one before it left. A
        bone that stays keeps its place and its turn. "carried" of the answer then tells for each bone the largest share it
        has of the weight of a piece; a piece is what hangs together over points.
          do             "bones"
          drop           names of bones that go, with all that hang on them and the pieces they carry; none when missing
          share          0 to 1: a piece goes with them when more than this share of its weight is theirs; 0.05 when missing.
                         Of a piece that stays, points go that are theirs by a half or more, with their faces, and what is
                         left of their weight goes to the nearest bone above that stays
          merge          names of bones that go, with all that hang on them, and leave their whole weight to the nearest bone
                         above that stays; none when missing
          rename         { "old name": "new name", … }; none when missing
          parent         { "bone": "the bone it hangs on from now on", … }; none when missing
          add            [{ "name": …, "at": …, … }, …], bones that are new and that no point goes with; none when missing

        Keys of an added bone; name and at have to be there:
          name           its name
          parent         the name of the bone it hangs on; none when missing
          at             [x, y, z], where its joint is
          turn           as the turn of a bone; not turned when missing

        Step cut: takes out every piece whose UVs lie whole in one of some rectangles of the first UV layer, such as a badge
        that has a corner of the picture to itself. A piece that reaches outside stays whole.
          do             "cut"
          rects          [[left, top, right, bottom], …], 1 to 64, in shares of the picture's width and height from its upper
                         left corner. It has to be there

        Step pose: bends the mesh by its bones and makes that its rest. First come the aims, then the turns, each in
        the order of the file, so name the upper arm before the forearm. All that hangs on a bone goes with it.
          do             "pose"
          aim            { "bone": { "with": …, "to": … }, … }; none when missing
          turn           { "bone": ["z", 40], … }: turned about the x, y or z of the mesh through its joint, by -360 to 360
                         degrees against the clock seen from where the axis points to; [[x, y, z], 40] turns about that
                         direction. None when missing
          rest           true, or false for bones that stay where they were while the mesh bends: it hangs on them so from then
                         on. True when missing

        Keys of an aim, which turns the bone by the shortest way; both have to be there:
          with           names of one bone or more that hang on it: the line from its joint to the middle of theirs is aimed
          to             [x, y, z], the direction the line has afterwards

        Step mark: marks faces for a later step. All that is given has to hold for a face, and one thing at least has to be
        given. A mark stays with its faces.
          do             "mark"
          as             the mark's name, no two the same. It has to be there
          bones          names of bones the face goes with
          below          true or false: whether bones that hang on these count with them; false when missing
          by             "share", when the weight its corners have on them is over a half on the mean, or "main", when for every
                         corner the bone it goes with most is one of them; share when missing
          materials      names of materials, one of which it has
          rects          as in cut: all its corners lie in one of them
          without        names of materials that it does not have

        Step smooth: gives the mesh new normals, smooth but for an edge where two faces meet at more than an angle. Edges of
        one face, of three, and between faces turned against each other are edges always.
          do             "smooth"
          angle          0 to 180, as in crease of soften. It has to be there
          over           { "a mark": "both", … }: marks over whose edges all is smooth, whatever the angle: "both" for edges
                         between two marked faces, "either" for those with a marked face on one side at least; none when missing

        Step backs: gives faces that can be seen from behind a twin that looks the other way, with all that belongs to the
        face. Looked at are the pieces that have an open edge: rays leave the back of each of their faces, and one that gets
        away shows that it can be seen. A face that has a lining already, no farther behind it than offset, gets no twin.
          do             "backs"
          offset         0.000001 to 1, how far behind its face a twin lies, in metres. It has to be there
          rays           1 to 1024, how many leave each face at its middle and, when none of them gets away, halfway to each
                         of its corners; 24 when missing
          reach          how far a ray looks, in metres; 2 when missing
          poses          [{ "bone": ["z", 40], … }, …]: poses in which is looked too, each a set of turns as in the step pose,
                         from the rest; {} is the rest itself. [{}] when missing; a file has up to 64 poses

        Step skeleton: gives a figure on two legs its bones, from marks on a picture of its front. First let the file draw that
        picture: { "name": "front", "size": 1000, "light": "flat", "parallel": true, "fit": "front" }, with "turn" so that the
        figure looks at you, and one from the side. Then mark on the front one where the joints are inside the figure, not where its
        clothes end. Right in the picture is the figure's left. How deep a joint lies is found: the middle of the figure there.
        Hips, spine and collar bones are placed between. With marks of the body the bones the mesh had go, and no point goes
        with the new ones before the step weights; marks of fingers alone add those to the bones there are.
          do             "skeleton"
          view           the name of the view that was marked, as it draws the mesh when this step begins. It has to be there. It
                         has no pose and no on; for the body, up is -30 to 30
          marks          { "neck": [500, 262], … }, dots from the picture's upper left corner. It has to be there

        Marks of the body, all of them in one step; when nothing of a side is marked it is mirrored at the neck:
          neck           where the neck begins: at the height of the collar bones' inner ends, also where a chin or a collar
                         hides it
          head           where the skull sits on the neck, at the height of the jaw's corners
          LeftShoulder   the middle of the shoulder's joint. So LeftElbow, and LeftWrist where the arm is narrowest before the
                         hand, and Right… for the others
          LeftHip        where the thigh turns, inside the pelvis: close under the belt, and 6 to 10 of 100 of the figure's
                         height above the place where the trousers part, which looks like it and is too low. So Right…
          LeftKnee       behind the middle of the kneecap
          LeftAnkle      where the shin bends against the foot: over the heel, at the upper rim of a low shoe, not in it
          LeftToe        the ball of the foot, where the toes bend. On the front picture only its place from side to side
                         and its height count; how far forward it lies is found from the foot's length. A plate the figure
                         stands on counts as foot: take it away first

        Marks of fingers, in the same step or in as many behind it as there are pictures. A picture shows them side by side, with
        a gap between: for arms that are out one from above, for arms that hang one from before and beside, turned by 45 to 70
        until the gaps are there, the right hand by as much below 0. Each has a box round the hand, "size" 1000 or more and
        "room" 1. A thumb that lies under the index finger gets a picture of its own: for arms that are out from before with up
        36, for arms that hang with a smaller turn. A joint lies in the middle of the first thing that the picture shows at
        the mark, so a hand may hang before a leg; an index knuckle marked where the web of the thumb begins lies too low. A hand
        of which nothing is marked is mirrored from the other when it has no fingers yet; so one hand is enough, and to mark both
        give each its steps. That holds for one step: what a later step marks on the first hand is not mirrored any more, so mark
        those fingers on the other hand too:
          LeftIndexKnuckle, LeftIndexTip    the knuckle that stands out on the back of the hand, about half the way from the
                         wrist to the middle finger's end and well behind the skin between the fingers; and the finger's end;
                         both or none. So Middle, Ring, Pinky, and Right…
          LeftThumbKnuckle, LeftThumbTip    where the whole thumb turns, in its ball close to the wrist; and its end
        A finger gets three bones, which begin at the knuckle, at 45 and at 75 of 100 of the line to the tip, each in the middle of
        the finger there. So the whole line has to lie on the finger. A hand that is one lump, as a fist or a mitten, is best
        left without: it is one bone then.

        To see where all joints came to lie, draw them: a view with "bones": true, from the front, from the side, and of a hand.

        The bones: Hips, Spine, Spine1, Spine2, Neck, Head, and with Left or Right before each Shoulder, Arm, ForeArm, Hand,
        UpLeg, Leg, Foot, ToeBase, HandIndex1 to HandIndex3 and so on. Each looks along its Y to the next one.

        Step weights: finds how much each point goes with which bone, from where the bones lie in the figure. A place goes with
        the bone that has the shortest way to it inside the figure, so the top of a skirt goes with the hips and its hem with
        the thigh that is near, and at a joint one bone passes smoothly into the next. Weights that were there go. A
        place that hangs together with no bone goes with the nearest one: a button does well so, while something large that
        floats, such as a hammer beside its figure, goes with several bones and tears. Leave such things out with leave or cut.
        Do it while the figure stands with its arms off its body, before pose, soften and reduce.
          do             "weights"
          bones          1 to 4, how many bones a point goes with at most; 4 when missing

        Step clip: gives the mesh a clip of another file, which may be a skeleton alone. Clips come after pose, skeleton and
        weights, which change what a clip stands on; turn, place and bones take the clips along.
          do             "clip"
          from           the path of a GLB, glTF or FBX file, as that of model
          clip           which of its clips: its name, or what stands in it behind the last "|". May be missing when there is one
          as             the name it gets here, which no other clip of the mesh has
          way            "as it is": onto the same skeleton. Every bone stands in each frame just where the clip has it.
                         "moved": onto that of another two-legged figure, which may look another way, stand otherwise at rest
                         and have more bones or fewer. Its limbs point where those of the clip do, and its hips go as far in
                         leg lengths. Bones are known by their names in the usual skeletons; those that have none here, such as
                         a tail, go along with what they hang on. Its soles may miss the ground by a little
          span           [0.2, 1.1], the first and the last second that are taken, each at the nearest frame; all when missing
          loop           true or false: whether it is to run round. One that ends otherwise than it begins gets its first frame
                         behind its last, and what would jump is shared out over its last quarter; false when missing
          grip           0 to 1, only with "moved": how far the hands are closed whose fingers the clip does not move; 0 when
                         missing, and they stay as at rest, mostly flat, which looks stiff. 0.4 is a loose hand, 0.8 a fist
          bones          { "a bone of the mesh": "the same in the clip", … }, for those that have another name there. With
                         "moved" also what a bone is, on either side: Hips, Neck, Head, and with Left or Right before each
                         Shoulder, Arm, ForeArm, Hand, UpLeg, Leg, Foot, ToeBase, HandIndex1 to HandIndex3 and so on

        Step animate: makes a clip from poses that are typed. All is told in angles and shares of the figure, which has to look
        along -Y, so the same keys fit every two-legged figure. A leg length is the way from hip over knee to ankle at rest.
          do             "animate"
          as             the name of the clip, which no other clip of the mesh has
          use            in place of keys, loop and mirror: one of the clips that are typed already, by its name; seconds may be
                         missing then
          seconds        how long it is; it has 30 frames a second, and the end is laid on the nearest of them: 0.95 becomes 0.933
          loop           true or false: whether it runs round, the last key going over into the first; false when missing
          mirror         true or false: whether the keys, all before "at" 0.5, come once more half a cycle later with left and right
                         exchanged, as in a walk; only with "loop"; false when missing
          keys           2 to 256 poses in the order of their moments, each a key of a pose
          bones          which bone is what where the names do not tell it, as in step ground

        A key of a pose: what one does not name goes on from the key before to the next one that names it. Between two keys nothing
        ever goes past either: a value turns round at its key, coming to rest there, and runs through a key that lies on its way.
          at             its moment, from 0, the beginning of the clip, to 1, its end
          hips           [left, back, up], how far the hips are from where they are at rest, in leg lengths: [0, 0, -0.1] is lower
          turn           { "spine": [4, 0, -12], "Head": [0, 0, 10], … }: how many degrees something is turned on top of what it hangs
                         on. The first leans it forwards, the second to its left, the third turns it to its left. "spine" is all of
                         the spine together; else Hips, Neck, Head and with Left or Right before each Shoulder, Arm, ForeArm, Hand,
                         UpLeg, Leg, Foot, ToeBase, HandIndex1 and so on. A foot is turned against the ground
          aim            { "LeftArm": [0.4, 0, -0.8], … }: which way a limb points, whatever the trunk does: [left, back, up] again,
                         so [0, -1, 0] is forwards. For Arm, ForeArm, Hand, UpLeg and Leg. A turn of the same bone comes on top of it
          feet           { "Left": { … }, "Right": { … } }: where the feet are; hips and knees are bent for it. A foot that no key
                         names stays on the ground where it is at rest, unless a key turns or aims that leg: in one clip a leg
                         goes by its foot or by its angles, and both are refused. The knee points between where the hips and
                         where the toes look, a pitch that points them down aside, so turn Hips or the foot to steer it
          grip           { "Left": 0.8 }: how far the fingers are closed, 0 to 1

        A foot in a pose:
          at             [left, back, up], how far it is from where it is at rest, laid flat, in leg lengths; [0, 0, 0] when missing
          pitch          by how many degrees its toes point down, or up when negative; 0 when missing. For it the foot rolls
                         over the ball of its toes, or over its heel, and its lowest point stays as high as at says, however
                         long the foot is; the toes themselves stay flat up to 35 degrees. So with the toes up the ankle
                         ends up behind and above at: a leg is stretched only by a place well beyond its length, up to 1.4.
                         To pivot a foot that stands, turn it by the third number of its turn beside this
          under          how far it has come sideways from its place at rest to right under its hip joint, 0 to 1; 0 when
                         missing, and at counts from there. Figures stand more or less astride: in a run take 1, or the shins
                         of one that stands wide swing outwards as they are lifted

        Step ground: puts clips on the ground, at height 0. Each is lifted or lowered as a whole until its lowest sole touches the
        ground, so a jump stays one. The figure has to look along -Y.
          do             "ground"
          clips          the names of the clips, or ["*"] for all there are by then
          hold           the feet that are held, of "Left" and "Right"; none when missing. As long as one stands, it stays where it
                         came down, its sole on the ground: hip and knee bend for it, forwards, and it is let go within a fifth of a
                         second. Where the leg is too short for that the foot follows as far as it goes. On the spot a foot
                         also stands while it hovers no higher than a twentieth of the figure's height, slowly and for a while.
                         One that goes to another place, faster than one and a half heights a second or farther than a tenth of
                         the height, does not stand, however low it goes: it is lifted clear of the ground on its way. Where both
                         are on their way at once and the lower sole hardly rises, one waits until the other is down, so that
                         one stands at every moment; where both rise, it is a jump and stays one. A foot that stands
                         all through a loop and turns meanwhile, on its toes and back on its heel, takes a short step, for else
                         it would end beside where it began. The answer tells that, a foot that stands at no moment, and by how
                         much a leg is too short
          speed          how fast the figure walks or runs by the clips, in metres a second: a held foot goes back by as much. 0, on the
                         spot, when missing. A clip that carries the figure along by itself has its own
          lies           true or false: whether the figure is lifted in each moment as far as anything of its skin would lie in the
                         ground, not its soles alone: for one that falls; false when missing
          stands         when a foot stands, where what is measured is not what is meant: { "Left": [[0, 0.3], [0.8, 0.1]] }, from and to
                         in seconds; a span that ends before it begins goes over the end of a loop
          bones          which bone is what where the names do not tell it, { "LeftFoot": "bone_17" }: UpLeg, Leg, Foot and ToeBase of
                         Left and Right

        Step check: looks at a clip as the mesh has it by then and puts what it finds into the answer, under "checks"; the mesh
        stays as it is. The figure has to look along -Y and to stand on the ground, at height 0.
          do             "check"
          clip           which clip
          speed          how fast the figure walks or runs by it, in metres a second; 0, on the spot, when missing
        What it says: "loop" is whether the clip ends as it begins, and the bone that jumps most from its end to its beginning;
        its "seam" is that jump against its steps beside it: 1 is a motion that stops dead there, 0 one that nobody sees. "feet"
        are the shares of the time each stands, from when to when, and how far it slides while it does: with a speed as a share
        of that, 0 being none, else as a share of the height; "inTheAir" is the longest time without a standing foot, in
        seconds. A clip that carries the hips along, as a fall does, is measured by
        the speed of that; "strays" is always how far a foot gets from where it came down, as a share of the height. "ground" is
        how deep the lowest sole goes and how high a standing one hangs, as shares of the height, and the lowest and highest the
        lowest point of the skin gets, in metres. "torn" are the edges of the skin that are drawn out to more than three times
        their length, at the worst moment, and where; how many are too many depends on the skin, so hold it against another
        clip of the same figure, such as "use": "slash". Moments are told in seconds, those of keys alone as shares of the clip.
        Nothing tells that a hand goes through a knee, or that a leg stays bent which was to be straight: only the pictures do.

        rounded does it as modelling programs do: evenNormals then keeps the normals in 16 bits, and shade reckons the
        points' normals in single precision and often leaves a card with front and back on the same points dark in the open.
        Leave it out, but where a file has to be, ray by ray, the one such a program made before.

        Usual order: soften, evenNormals, shade, reduce. soften takes in only the shape: normals that were typed are lost.

        Example, a whole file; dlender mesh gutter.json --fbx gutter.fbx --picture gutter.png:
        {{Example}}

        Usual order for a finished model that is too heavy: keep, weld with bare, mend, turnOut, reduce, mend, turnOut, unwrap,
        bake, place; of a row of things split comes first. bare drops the look, which the kept mesh still has and bake brings
        back; reducing opens small holes again, so mend and turnOut come twice. In the answer look at "openEdges" and "inward".

        Example, chair.json beside chair.glb; dlender mesh chair.json --fbx new.fbx --colour new-colour.png --normals new-normals.png
        --picture new.png, which writes new-front.png and new-side.png:
        {{ModelExample}}

        Example of a model with bones, guard.json beside guard.glb; dlender mesh guard.json --glb new.glb --picture new.png:
        {{GuardExample}}

        How to type a clip. The figure has bones, stands upright on the ground and looks along -y; else turn and place it first:
        1. Think of the few poses that make the movement: the stand, the wind-up, the farthest point, a moment of rest there, the
           way back to the stand. A strike lands between 0.3 and 0.6 of its clip, 0.1 to 0.15 of it after the end of the wind-up.
        2. Type them as keys. First hips and feet, then turn of Hips, spine and Head, then the arms by aim. Begin with hips at
           [0, 0, -0.08]: a leg that is all but straight snaps. The trunk goes first in a strike: turn Hips and spine one way in
           the wind-up and the other way in the blow, and Head against them, so that the eyes stay on the goal.
        3. A foot that goes elsewhere is lifted straight up, goes over and comes straight down, or it slides: a key at which it
           still stands, one 0.05 to 0.07 leg lengths above that place, one as high above the new place, one down on it. Leave it off the
           ground for 0.15 seconds or more, else it counts as standing. While one foot is up the other stands, but in a jump.
        4. Behind it ground, with hold and for a walk or a run with speed, then check, then two views, "turn" 0 and 90, with
           "parallel": true and ten or more moments. A walk is typed by one half: "loop" and "mirror" true, keys before 0.5.
        5. Look at the pictures, then at "checks" of the answer. "strays" over 0.01, or with a speed "slide" over 0.2: a foot
           that moves while it is down; give it the keys of 3, or for a walk places that go back as fast as the speed. "depth"
           over 0.01: a foot too low, or a leg asked to go too far, which "notes" tells. A foot that does not stand when it
           should: see "from". "torn": look at its moment and bone; an upper arm far behind the body with the forearm in front
           tears a shoulder, a thigh drawn far up a skirt. "seam" over 0.9 in a loop: its first and last poses move unalike.
        Numbers to begin with, as [left, back, up]: an arm that hangs [0.2, 0, -1], a fist before the chest aim LeftArm
        [0.45, -0.3, -0.85] and LeftForeArm [-0.1, -0.9, 0.4], an arm straight ahead [0, -1, 0]; of the right the first number
        has the other sign. A step forwards is a foot at [0, -0.4, 0]; a run lifts its heel to about 0.45. A kick with the
        right foot: hips over the left one [0.28, -0.05, -0.08], the foot under the raised thigh [0.25, -0.1, 0.6] with pitch 25,
        stretched at the height of the hips [0.4, -1.4, 1.05] with pitch -50, folded again on its way
        back. Places count from where the foot itself is at rest: one that is to come before the middle of the body, or before
        hips that went aside, needs that way too, in the first number.

        Example of a typed clip, dodge.json beside guard.glb; dlender mesh dodge.json --clips new.fbx --picture new.png, which
        writes new@dodge.fbx, new-front-0.png and so on:
        {{TypedExample}}

        How to move a clip from another figure. Name its file in a step clip with "way": "moved"; when the file holds several
        and none is named, the answer tells which. "loop" closes one that is to run round. Then ground and check as above: the
        speed at which "slide" is least is the one the clip was made for, so try some with one check each. When a bone is
        not found, the answer says which, and "bones" of the step tells it.

        Example of a moved clip, and of one that is typed already, moves.json beside guard.glb and library.glb; dlender mesh
        moves.json --glb new.glb --picture new.png:
        {{MovedExample}}

        How to give a figure bones. It stands upright, looks along -y, and its arms are off its body:
        1. Name the model and a view of its front alone, no steps, and look at the picture: dlender mesh figure.json --picture
           figure.png writes figure-front.png. Is a joint hidden or the picture small, make it larger or add a view.
        2. Write the dots of the marks down. A joint is in the middle of its limb, not on its rim, and under the clothes.
        3. Add skeleton and weights, a view with "bones": true from the front and one from the side, and one or two with a pose
           that bends elbows and knees by 60 or more. Look at them: a bone beside its limb, or a limb that bends beside its
           joint, is a mark to be moved. The one from the side shows the depth: hair, fur or a cape right behind a joint counts
           as body and pulls it back. Then mark on a view from the front with "up" 20 to 30 or -20 to -30, and "room" 1.35 so that
           all is in it, where the line through the joint misses the hair.
        4. Fingers last: a view of the hand, a step skeleton with their marks before weights, and views on the hand with
           "bones": true from two sides, for from one side a bone in the wrong depth looks right; and one with the fingers bent.
        A file has up to 16 views, those that the steps name among them; the ones that only check may stand in a second file with
        the same steps.

        For a box: its shares go from the figure's right, front and floor. On a front picture as in the example with "fit": "front"
        and the usual room, a figure higher than wide has its floor at 976 of 1000 dots and its top at 24. Where the view is turned,
        the shares from the front count too: read off a picture from the side how far back the hand hangs, or it leaves the box.

        For a pose that checks: LeftForeArm ["z", -70] when the arms are out and ["x", -70] when they hang, LeftHandIndex1 to 3
        ["y", 45], LeftUpLeg ["x", -50], LeftLeg ["x", 70], Neck ["x", 20]. On the right z and y have the other sign, x the same.

        Example, figure.json beside figure.glb; dlender mesh figure.json --fbx new.fbx --picture new.png:
        {{RigExample}}

        """;
}
