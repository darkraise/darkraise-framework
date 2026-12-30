namespace Darkraise.Tests.Models.Rigging;

/// <summary>
/// A painted doll with every bone a walk knows, 180 dots tall: a dot is a hundredth of a metre and the ground is row 200.
/// It walks without a fault.
/// </summary>
internal static class WalkingDoll
{
    public const string Walk = """ "walk": {} """;

    public const string Bones = """
        "hips": { "from": [0, 0, 108], "to": [0, 0, 98] },
        "spine": { "from": [0, 0, 98], "to": [0, 0, 84], "parent": "hips" },
        "chest": { "from": [0, 0, 84], "to": [0, 0, 62], "parent": "spine" },
        "neck": { "from": [0, 0, 62], "to": [0, 0, 54], "parent": "chest" },
        "head": { "from": [0, 0, 54], "to": [0, 0, 20], "parent": "neck" },
        "shoulder.L": { "from": [4, 0, 67], "to": [16, 0, 67], "parent": "chest" },
        "upper.L": { "from": [18, 0, 68], "to": [27, 0, 94], "parent": "shoulder.L" },
        "lower.L": { "from": [27, 0, 94], "to": [33, -1, 118], "parent": "upper.L" },
        "hand.L": { "from": [33, -1, 118], "to": [35, -2, 130], "parent": "lower.L" },
        "thigh.L": { "from": [8, 0, 108], "to": [8, 0, 150], "parent": "hips" },
        "shin.L": { "from": [8, 0, 150], "to": [8, 2, 188], "parent": "thigh.L" },
        "foot.L": { "from": [8, 2, 188], "to": [8, -12, 196], "parent": "shin.L" },
        "skirt": { "from": [13, 0, 100], "to": [26, 0, 140], "parent": "hips", "ring": 8 }
        """;

    private const string Parts = """
        { "name": "head", "shape": "loft", "colour": "skin", "steps": 10, "bones": "head",
          "rows": { "20": [-3, 3, -3, 3], "28": [-13, 13, -13, 13], "44": [-16, 16, -15, 16], "58": [-6, 6, -6, 7] } },
        { "name": "body", "shape": "loft", "colour": "cloth", "steps": 24,
          "bones": ["hips", { "to": "spine", "rows": { "90": 1, "106": 0 } }, { "to": "chest", "rows": { "76": 1, "92": 0 } },
                    { "to": "neck", "rows": { "56": 1, "64": 0 } }],
          "rows": { "54": [-4, 4, -4, 4], "62": [-6, 6, -5, 5], "68": [-18, 18, -9, 10], "90": [-13, 13, -10, 9], "107": [-15, 15, -10, 10] } },
        { "name": "arm.L", "shape": "tube", "colour": "skin", "columns": 12, "steps": 30,
          "path": [[13, 0, 68, 4], [18, 0, 69, 5], [27, 0, 94, 4], [33, -1, 118, 3], [35, -2, 130, 3]],
          "bones": ["shoulder.L", { "to": "upper.L" }, { "to": "lower.L" }, { "to": "hand.L" }],
          "modifiers": [{ "kind": "mirror" }] },
        { "name": "leg.L", "shape": "tube", "colour": "skin", "columns": 14, "steps": 40,
          "path": [[8, 0, 103, 5.5], [8, 0, 150, 5], [8, 2, 188, 3.5], [8, 2, 194, 3]],
          "bones": ["hips", { "to": "thigh.L" }, { "to": "shin.L" }, { "to": "foot.L" }],
          "modifiers": [{ "kind": "mirror" }] },
        { "name": "shoe.L", "shape": "tube", "colour": "cloth", "columns": 14, "steps": 10, "bones": "foot.L",
          "path": [[8, 6, 194, 5], [8, -13, 195, 5]], "modifiers": [{ "kind": "mirror" }] },
        { "name": "skirt", "shape": "loft", "colour": "cloth", "columns": 40, "steps": 14, "lids": false,
          "rows": { "98": [-18, 18, -13, 13], "140": [-28, 28, -24, 24] },
          "bones": ["hips", { "to": "skirt", "rows": { "100": 0, "116": 1 } }],
          "modifiers": [{ "kind": "thickness", "by": 1 }] }
        """;

    /// <summary>The whole file.</summary>
    public static string Text { get; } = With(Bones, Walk);

    /// <summary>The doll with other bones or another walk, each with its key where it has one.</summary>
    /// <param name="bones">The bones, without the braces round them.</param>
    /// <param name="walk">The walk with its key, or a line without it.</param>
    /// <param name="parts">The parts, those of the doll when null.</param>
    public static string With(string bones, string walk, string? parts = null) =>
        $$"""
            { "dlender": 1, "name": "doll", "views": { "metresPerDot": 0.01, "groundRow": 200 },
              "colours": { "skin": "#E8C09A", "cloth": "#5A78B8" }, "paint": { "sheet": 512 },
              "rig": { {{bones}} }, {{walk}}{{(walk.Length == 0 ? "" : ",")}}
              "parts": [ {{parts ?? Parts}} ] }
            """;
}
