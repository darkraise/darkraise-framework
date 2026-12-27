using System.Numerics;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Gltf;
using Darkraise.Models.Painting;
using Darkraise.Models.Rigging;
using Darkraise.Tests.Models.Building;
using Darkraise.Tests.Models.Painting;

namespace Darkraise.Tests.Models.Rigging;

/// <summary>Bones read from a parts file and the skin that hangs on them, held at every point.</summary>
public sealed class FigureRigTests
{
    /// <summary>An arm that hangs straight down from row 80 to 160, its elbow at row 120.</summary>
    private const string ArmBones = """
        "chest": { "from": [0, 0, 100], "to": [0, 0, 70] },
        "upper.L": { "from": [20, 0, 80], "to": [20, 0, 120], "parent": "chest" },
        "lower.L": { "from": [20, 0, 120], "to": [20, 0, 160], "parent": "upper.L" }
        """;

    private const string Arm = """
        { "name": "arm.L", "shape": "tube", "columns": 12, "steps": 40, "path": [[20, 0, 80, 5], [20, 0, 160, 5]],
          "bones": ["upper.L", { "to": "lower.L" }], "modifiers": [{ "kind": "mirror" }] }
        """;

    private const string Tall = """ "shape": "tube", "columns": 8, "steps": 20, "path": [[0, 0, 80, 5], [0, 0, 160, 5]] """;

    [Fact]
    public void AnArmOfTwoBones_BendsAtItsJoint()
    {
        RiggedFigure figure = RiggedFigure.Of(ArmBones, Arm);
        Vector3[] rest = figure.Figure.Dots("arm.L");

        Vector3[] bent = figure.Bent("arm.L", ("lower.L", 90));

        // The bend is soft over 0.15 of the lower arm to both sides of row 120, so over 6 dots.
        for (int i = 0; i < rest.Length; i++)
        {
            Vector3 at = rest[i];
            if (at.Z < 113.9)
                AssertNear(at, bent[i]);
            else if (at.Z > 126.1)
                AssertNear(new Vector3(at.X, 120 - at.Z, 120 + at.Y), bent[i]);
            else
                Assert.InRange(Vector3.Distance(bent[i], new Vector3(20, 0, 120)), 0, 9);
        }
    }

    [Fact]
    public void AtRest_NoPointMoves()
    {
        RiggedFigure figure = RiggedFigure.Of(ArmBones, Arm);

        Vector3[] rest = figure.Figure.Dots("arm.L");
        Vector3[] posed = figure.Bent("arm.L");

        Assert.Equal(rest, posed);
    }

    [Fact]
    public void ABoneInL_MakesTheOneInR_AndTheMirroredPartFollowsIt()
    {
        RiggedFigure figure = RiggedFigure.Of(ArmBones, Arm);

        Assert.Equal(["chest", "upper.L", "upper.R", "lower.L", "lower.R"], figure.Figure.Bones.Select(bone => bone.Name));
        Vector3[] rest = figure.Figure.Dots("arm.R");
        AssertAllNear(rest, figure.Bent("arm.R", ("lower.L", 90)));
        Vector3[] bent = figure.Bent("arm.R", ("lower.R", 90));
        for (int i = 0; i < rest.Length; i++)
            if (rest[i].Z > 126.1)
                AssertNear(new Vector3(rest[i].X, 120 - rest[i].Z, 120 + rest[i].Y), bent[i]);
        Assert.All(rest, at => Assert.InRange(at.X, -25.1, -14.9));
    }

    [Fact]
    public void ManyBlends_LeaveTheFourStrongestBones_AndTheirWeightsAreWhole()
    {
        string bones = string.Join(
            ", ",
            Enumerable
                .Range(0, 7)
                .Select(i => $$""" "b{{i}}": { "from": [0, 0, {{80 + (10 * i)}}], "to": [0, 0, {{90 + (10 * i)}}] } """)
        );
        string blends = string.Join(", ", Enumerable.Range(1, 6).Select(i => $$"""{ "to": "b{{i}}", "rows": { "0": 0.5 } }"""));

        RiggedFigure figure = RiggedFigure.Of(bones, $$"""{ "name": "a", {{Tall}}, "bones": ["b0", {{blends}}] }""");

        // Each takes half of what stands before it: 1/64, 1/64, 1/32, 1/16, 1/8, 1/4, 1/2.
        foreach (Dictionary<string, double> weights in figure.Weights("a"))
        {
            Assert.Equal(["b6", "b5", "b4", "b3"], weights.OrderByDescending(one => one.Value).Select(one => one.Key));
            Assert.Equal(1, weights.Values.Sum(), 1e-6);
            Assert.Equal(8.0 / 15, weights["b6"], 1e-6);
        }
    }

    [Fact]
    public void ABlend_TakesItsShareWhereItSays()
    {
        const string Bones = """
            "a": { "from": [0, 0, 80], "to": [0, 0, 120] },
            "b": { "from": [0, 0, 120], "to": [0, 0, 160], "parent": "a" }
            """;

        RiggedFigure figure = RiggedFigure.Of(
            Bones,
            $$"""{ "name": "rows", {{Tall}}, "bones": ["a", { "to": "b", "rows": { "100": 0, "140": 1 } }] }""",
            $$"""{ "name": "between", {{Tall}}, "bones": ["a", { "to": "b", "between": [[0, 0, 100], [0, 0, 140]] }] }""",
            $$"""{ "name": "along", {{Tall}}, "bones": ["a", { "to": "b", "along": { "0.5": 0, "0.51": 1 } }] }""",
            $$"""{ "name": "across", "shape": "loft", "columns": 24, "rows": { "80": [-5, 5, -5, 5], "160": [-5, 5, -5, 5] }, "bones": ["a", { "to": "b", "across": { "0": 0, "0.5": 1, "1": 0 } }] }""",
            $$"""{ "name": "table", {{Tall}}, "bones": ["a", { "to": "b", "table": { "0": [0], "1": [0.5] } }] }"""
        );

        Assert.Equal((0, 0.5, 1), (At("rows", 100), At("rows", 120), At("rows", 144)));
        Assert.Equal((0, 0.3, 1), (At("between", 100), At("between", 112), At("between", 144)));
        Assert.Equal((0, 1), (At("along", 116), At("along", 128)));
        Assert.Equal((0, 0.25, 0.5), (At("table", 80), At("table", 120), At("table", 160)));
        Assert.Equal(1, At("across", 120, 5));
        Assert.Equal(0, At("across", 120, -5));

        double At(string part, double row, double y = -5) =>
            Math.Round(figure.WeightsAt(part, 0, y, row).GetValueOrDefault("b"), 4);
    }

    [Fact]
    public void ARing_SharesRoundTheFigure()
    {
        const string Bones = """
            "hips": { "from": [0, 0, 110], "to": [0, 0, 90] },
            "skirt": { "from": [15, 0, 110], "to": [40, 0, 190], "parent": "hips", "ring": 6 }
            """;
        const string Panel = """
            "shape": "loft", "columns": 24, "steps": 12, "rows": { "90": [-15, 15, -15, 15], "190": [-40, 40, -40, 40] }
            """;

        RiggedFigure figure = RiggedFigure.Of(
            Bones,
            $$"""{ "name": "skirt", {{Panel}}, "bones": ["hips", { "to": "skirt" }] }""",
            """
            { "name": "bag.L", "shape": "tube", "columns": 8, "path": [[30, -17.3, 150, 3], [30, -17.3, 170, 3]],
              "bones": "skirt", "modifiers": [{ "kind": "mirror" }] }
            """
        );

        Assert.Equal(
            ["hips", "skirt.0", "skirt.1", "skirt.2", "skirt.3", "skirt.4", "skirt.5"],
            figure.Figure.Bones.Select(bone => bone.Name)
        );
        Assert.Equal(["skirt.0"], figure.WeightsAt("skirt", 0, -40, 190).Keys);
        Assert.Equal(["skirt.3"], figure.WeightsAt("skirt", 0, 40, 190).Keys);
        Dictionary<string, double> side = figure.WeightsAt("skirt", 40, 0, 190);
        Assert.Equal((0.5, 0.5), (Math.Round(side["skirt.1"], 4), Math.Round(side["skirt.2"], 4)));
        Assert.Equal(["hips"], figure.WeightsAt("skirt", 0, -15, 90).Keys);
        Assert.InRange(figure.WeightsAt("bag.L", 30, -17.3, 160)["skirt.1"], 0.9, 1);
        Assert.InRange(figure.WeightsAt("bag.R", -30, -17.3, 160)["skirt.5"], 0.9, 1);

        // A bone of the ring begins where its place in the ring is: a sixth round, 15 dots out.
        Matrix4x4 bone = Assert.Single(figure.Model.Skins).InverseBindMatrices[2];
        AssertNear(new Vector3(-13, -90, -7.5f), bone.Translation * 100, 0.1f);
    }

    [Fact]
    public void TheGlbReadBack_HasTheSameSkinAndSheet()
    {
        FigureFile file = Figures.Read(
            RiggedFigure
                .Text(ArmBones, Arm)
                .Replace("\"rig\"", "\"paint\": { \"sheet\": 512 }, \"rig\"", StringComparison.Ordinal)
        );
        BuiltFigure figure = FigureRig.Bind(file, FigurePainter.Paint(file, FigureBuilder.Build(file)));

        using IByteSource source = ByteSource.FromMemory(figure.Glb());
        Model read = new GltfReader().Read(source, new ModelReadOptions(), CancellationToken.None);

        ModelSkin skin = Assert.Single(read.Skins);
        ModelSkin made = Assert.Single(figure.Model.Skins);
        Assert.Equal(figure.Bones.Select(bone => bone.Name), skin.Joints.Select(joint => read.Nodes[joint].Name));
        Assert.Equal(made.InverseBindMatrices, skin.InverseBindMatrices);
        Assert.Single(read.Images);
        foreach (string part in new[] { "arm.L", "arm.R" })
        {
            ModelNode node = Assert.Single(read.Nodes, node => node.Name == part);
            Assert.Equal(0, node.Skin);
            Assert.Equal(
                figure.Mesh(part).Influences.ToArray(),
                Assert.Single(read.Meshes[node.Mesh!.Value].Primitives).Influences.ToArray()
            );
        }
    }

    [Fact]
    public void TheNumbersOfTheRig_AreCountedApartFromThoseOfTheShapes()
    {
        FigureFile file = Figures.Read(
            RiggedFigure.Text(
                ArmBones,
                Arm.Replace(
                    "{ \"to\": \"lower.L\" }",
                    "{ \"to\": \"lower.L\", \"rows\": { \"110\": 0, \"130\": 1 } }",
                    StringComparison.Ordinal
                )
            )
        );

        BuiltFigure figure = FigureRig.Bind(file, FigureBuilder.Build(file));

        // Three bones of six numbers and two rows with their strengths; then the scale, columns, steps and path.
        Assert.Equal((22, 13), (figure.RigNumbers, figure.Numbers));
        Assert.All(figure.Parts, part => Assert.Equal(10, part.Numbers));
    }

    [Fact]
    public void AFigureWithoutARigOrWithOneAlready_IsRefused()
    {
        FigureFile plain = Figures.Read(Figures.File($$"""{ "name": "a", {{Tall}} }"""));
        FigureFile rigged = Figures.Read(RiggedFigure.Text(ArmBones, Arm));
        BuiltFigure figure = FigureRig.Bind(rigged, FigureBuilder.Build(rigged));

        Assert.Throws<ArgumentException>(() => FigureRig.Bind(plain, FigureBuilder.Build(plain)));
        Assert.Throws<ArgumentException>(() => FigureRig.Bind(rigged, figure));
        Assert.Empty(FigureBuilder.Build(plain).Bones);
    }

    [Fact]
    public void AStop_IsHeard()
    {
        FigureFile file = Figures.Read(RiggedFigure.Text(ArmBones, Arm));
        BuiltFigure figure = FigureBuilder.Build(file);

        Assert.ThrowsAny<OperationCanceledException>(() => FigureRig.Bind(file, figure, new CancellationToken(canceled: true)));
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, float within = 0.01f) =>
        Assert.True(Vector3.Distance(expected, actual) <= within, $"expected {expected}, is {actual}");

    private static void AssertAllNear(Vector3[] expected, Vector3[] actual)
    {
        for (int i = 0; i < expected.Length; i++)
            AssertNear(expected[i], actual[i]);
    }
}
