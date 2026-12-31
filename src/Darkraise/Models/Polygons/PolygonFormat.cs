using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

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
        "named",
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
    /// The short page: the keys that most files need, a line for each page there is, the usual orders of the steps and
    /// <see cref="ModelExample"/>.
    /// </summary>
    public static string Overview => PolygonPages.Overview;

    /// <summary>
    /// All pages of a mesh file, one after the other: what it is, its keys with their ranges, <see cref="Example"/>,
    /// <see cref="ModelExample"/>, <see cref="GuardExample"/>, <see cref="RigExample"/>,
    /// <see cref="TypedExample"/> and <see cref="MovedExample"/>.
    /// </summary>
    public const string Page = $$"""
        {{PolygonPages.File}}

        {{PolygonPages.Views}}

        {{PolygonPages.Soften}}

        {{PolygonPages.EvenNormals}}

        {{PolygonPages.Shade}}

        {{PolygonPages.Reduce}}

        {{PolygonPages.Split}}

        {{PolygonPages.Turn}}

        {{PolygonPages.Weld}}

        {{PolygonPages.Mend}}

        {{PolygonPages.TurnOut}}

        {{PolygonPages.Keep}}

        {{PolygonPages.Unwrap}}

        {{PolygonPages.Bake}}

        {{PolygonPages.Place}}

        {{PolygonPages.Bones}}

        {{PolygonPages.Cut}}

        {{PolygonPages.Pose}}

        {{PolygonPages.Mark}}

        {{PolygonPages.Smooth}}

        {{PolygonPages.Backs}}

        {{PolygonPages.Skeleton}}

        {{PolygonPages.Weights}}

        {{PolygonPages.Clip}}

        {{PolygonPages.Animate}}

        {{PolygonPages.Ground}}

        {{PolygonPages.Check}}

        {{PolygonPages.Heavy}}

        {{PolygonPages.Change}}

        {{PolygonPages.Typing}}

        {{PolygonPages.Moving}}

        {{PolygonPages.Rig}}

        {{PolygonPages.Named}}
        """;

    /// <summary>A whole mesh file whose numbers have names: a wedge, whose slope is a little steeper or flatter by the seed.</summary>
    public const string NamedExample = """
        {
          "version": 1,
          "name": "wedge",
          "named": { "wide": 0.6, "long": "=wide*1.5", "high": "=any(0.25, 0.35)", "grey": 0.4, "seed": 1 },
          "points": ["=-wide/2",0,0, "=wide/2",0,0, "=wide/2","=long",0, "=-wide/2","=long",0,
                     "=-wide/2","=long","=high", "=wide/2","=long","=high"],
          "sizes": [4, 4, 4, 3, 3],
          "corners": [0,3,2,1, 0,1,5,4, 2,3,4,5, 0,4,3, 1,2,5],
          "materials": [{ "name": "stone", "colour": ["=grey", "=grey", "=grey*0.9"] }]
        }
        """;

    /// <summary>The names of the pages: those of the file and of whole jobs, then those of the steps.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [.. PolygonPages.About.Concat(PolygonPages.Steps).Select(page => page.Name)];

    /// <summary>The names of the steps, each of which has a page.</summary>
    public static IReadOnlyList<string> Steps { get; } = [.. PolygonPages.Steps.Select(page => page.Name)];

    /// <summary>One page: a step, a part of the file, or a whole job.</summary>
    /// <param name="name">One of <see cref="Names"/>.</param>
    /// <returns>The page.</returns>
    /// <exception cref="ArgumentException">There is no such page; the message names the nearest.</exception>
    public static string PageOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        PolygonPage page =
            PolygonPages.About.Concat(PolygonPages.Steps).FirstOrDefault(page => page.Name == name)
            ?? throw new ArgumentException($"there is no page '{name}'; the nearest is '{FileNode.Nearest(name, [.. Names])}'");
        return page.Text;
    }
}
