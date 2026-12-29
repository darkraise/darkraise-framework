using System.Numerics;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonSkinTests
{
    private static readonly Quaternion Quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);

    [Fact]
    public void ASkin_ComesAlong_WithItsBonesAtRest_AndTheWeightsOfEachPoint()
    {
        // The hip at 1 m, turned a quarter about X; the knee half a metre along the hip's own Y, which is the world's Z then.
        Model model = Doll(
            new NodeTransform(new Vector3(0, 1, 0), Quarter, Vector3.One),
            new NodeTransform(new Vector3(0, .5f, 0), Quaternion.Identity, Vector3.One)
        );

        PolygonMesh mesh = PolygonModel.Open(model);

        mesh.Check();
        PolygonSkin skin = mesh.Skin!;
        Assert.Equal(["hip", "knee"], skin.Bones.Select(bone => bone.Name));
        Assert.Equal([-1, 0], skin.Bones.Select(bone => bone.Parent));
        // Y up (0, 1, .5) is Z up (0, -.5, 1).
        Near(new Vector3(0, 0, 1), skin.Bones[0].Place);
        Near(new Vector3(0, -.5f, 1), skin.Bones[1].Place);
        // In the file its own Y points along Z, to the front, and its Z down; here the front is -Y.
        Near(-Vector3.UnitY, Vector3.Transform(Vector3.UnitY, skin.Bones[1].Turn));
        Near(-Vector3.UnitZ, Vector3.Transform(Vector3.UnitZ, skin.Bones[1].Turn));
        Near(Vector3.UnitX, Vector3.Transform(Vector3.UnitX, skin.Bones[1].Turn));
        // The file is at rest as it was bound, so its points lie where the file has them.
        Near([new(0, 0, 0), new(1, 0, 0), new(0, 0, 1)], mesh.Points.ToArray());
        Assert.Equal([(0, 1f), (1, 1f), (0, .75f)], skin.Weights.ToArray().Select(at => ((int)at.Joint0, at.Weights.X)));
        Assert.Equal((1, .25f), (skin.Weights.Span[2].Joint1, skin.Weights.Span[2].Weights.Y));
        Assert.Equal(0, skin.Unweighted);
    }

    [Fact]
    public void ASkinnedGlb_IsOpenedAsTheModelItWasWrittenFrom()
    {
        Model model = Doll(
            new NodeTransform(new Vector3(0, 1, 0), Quarter, Vector3.One),
            new NodeTransform(new Vector3(0, .5f, 0), Quaternion.Identity, Vector3.One),
            Matrix4x4.CreateScale(.5f)
        );
        using var file = new MemoryStream();
        GlbWriter.Write(model, file);
        using IByteSource source = ByteSource.FromMemory(file.ToArray());

        PolygonMesh read = PolygonModel.Open(new GltfReader().Read(source, new ModelReadOptions()));
        PolygonMesh made = PolygonModel.Open(model);

        read.Check();
        Near(made.Points.ToArray(), read.Points.ToArray());
        Assert.Equal(made.Skin!.Bones.Select(bone => (bone.Name, bone.Parent)), read.Skin!.Bones.Select(b => (b.Name, b.Parent)));
        foreach ((PolygonBone one, PolygonBone other) in made.Skin.Bones.Zip(read.Skin.Bones))
        {
            Near(one.Place, other.Place);
            Assert.Equal(1, MathF.Abs(Quaternion.Dot(one.Turn, other.Turn)), 1e-6f);
        }

        Assert.Equal(made.Skin.Weights.ToArray(), read.Skin.Weights.ToArray());
    }

    [Fact]
    public void ASkinnedFbx_BringsItsBones_TheEndOfAChainToo_AndAPointWithoutAClusterGoesWithNone()
    {
        // Centimetres: the hip at 1 m and the knee half a metre above it, which has no weight itself but a bone at its end.
        byte[] file = FbxTestFiles.Scene(
            [
                FbxTestFiles.Mesh(10, "body", FbxTestFiles.QuadVertices, [0, 1, 2, ~3]),
                FbxTestFiles.Model(1, "body"),
                FbxTestFiles.Model(2, "hip", "LimbNode", FbxRecord.Vector("Lcl Translation", 0, 100, 0)),
                FbxTestFiles.Model(3, "knee", "LimbNode", FbxRecord.Vector("Lcl Translation", 0, 50, 0)),
                FbxTestFiles.Model(4, "end", "LimbNode", FbxRecord.Vector("Lcl Translation", 0, 25, 0)),
                new FbxRecord("Deformer", 40L, "Skin\0\u0001Deformer", "Skin"),
                FbxTestFiles.Cluster(41, [0, 1], [1, .5], FbxTestFiles.TranslationMatrix(0, -100, 0), Placed(100)),
                FbxTestFiles.Cluster(42, [1, 2], [.5, 1], FbxTestFiles.TranslationMatrix(0, -150, 0), Placed(150)),
            ],
            [
                (1, 0, null),
                (2, 0, null),
                (3, 2, null),
                (4, 3, null),
                (10, 1, null),
                (40, 10, null),
                (41, 40, null),
                (42, 40, null),
                (2, 41, null),
                (3, 42, null),
            ],
            FbxRecord.Properties70(FbxRecord.Number("UnitScaleFactor", 1))
        );
        using IByteSource source = ByteSource.FromMemory(file);

        PolygonMesh mesh = PolygonModel.Open(new FbxReader().Read(source, new ModelReadOptions()));

        mesh.Check();
        Assert.Equal([("hip", -1), ("knee", 0), ("end", 1)], mesh.Skin!.Bones.Select(bone => (bone.Name, bone.Parent)));
        Near(new Vector3(0, 0, 1.75f), mesh.Skin.Bones[2].Place);
        Near([new(0, 0, 0), new(.01f, 0, 0), new(.01f, 0, .01f), new(0, 0, .01f)], mesh.Points.ToArray());
        JointInfluences[] weights = mesh.Skin.Weights.ToArray();
        Assert.Equal(
            [new Vector4(1, 0, 0, 0), new Vector4(.5f, .5f, 0, 0), new Vector4(1, 0, 0, 0), default],
            weights.Select(at => at.Weights)
        );
        Assert.Equal([0, 0, 1], weights.Take(3).Select(at => (int)at.Joint0));
        Assert.Equal(1, mesh.Skin.Unweighted);

        static double[] Placed(double y) => FbxTestFiles.TranslationMatrix(0, y, 0);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(.01f, .01f, .01f)]
    [InlineData(-1, 1, 1)]
    [InlineData(2, -3, .5f)]
    public void NodesTurnedScaledAndMirroredAboveTheBones_GiveTrueTurns_AndLeaveThePointsAtRest(float x, float y, float z)
    {
        var above = Matrix4x4.CreateScale(x, y, z) * Matrix4x4.CreateRotationZ(1) * Matrix4x4.CreateTranslation(3, 2, 1);
        Model model = Doll(NodeTransform.Identity, NodeTransform.Identity with { Translation = Vector3.UnitY }, above);

        PolygonMesh mesh = PolygonModel.Open(model);

        mesh.Check();
        Near(
            [
                .. Corner.Select(p =>
                {
                    Vector3 at = Vector3.Transform(p, above);
                    return new Vector3(at.X, -at.Z, at.Y);
                }),
            ],
            mesh.Points.ToArray()
        );
        Vector3 knee = Vector3.Transform(Vector3.UnitY, above);
        Near(new Vector3(knee.X, -knee.Z, knee.Y), mesh.Skin!.Bones[1].Place);
        Assert.All(mesh.Skin.Bones, bone => Assert.Equal(1, bone.Turn.Length(), 1e-5f));
        // The bone's own Y goes where the nodes take it, mirrored or not.
        Vector3 own = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, above));
        Vector3 turned = Vector3.Transform(Vector3.UnitY, mesh.Skin.Bones[1].Turn);
        Near(new Vector3(own.X, -own.Z, own.Y), turned);
    }

    [Fact]
    public void TwoMeshesWithASkinEach_BecomeOne_WithEachBoneOnce()
    {
        // The second skin knows the knee alone, as its joint 0, and the scarf that a node without a skin draws hangs on the knee.
        Model one = Doll(NodeTransform.Identity, NodeTransform.Identity with { Translation = Vector3.UnitY });
        MeshPrimitive second = Shape([Whole(0), Whole(0), Whole(0)], new Vector3(5, 0, 0));
        MeshPrimitive scarf = Shape([], new Vector3(9, 0, 0));
        var model = new Model
        {
            Nodes =
            [
                .. one.Nodes.Take(2),
                new ModelNode
                {
                    Name = "knee",
                    Parent = 1,
                    Children = [5],
                    LocalTransform = Matrix4x4.CreateTranslation(Vector3.UnitY),
                },
                one.Nodes[3],
                new ModelNode { Mesh = 1, Skin = 1 },
                new ModelNode { Mesh = 2, Parent = 2 },
            ],
            SceneRoots = [0, 3, 4],
            Meshes = [one.Meshes[0], new ModelMesh { Primitives = [second] }, new ModelMesh { Primitives = [scarf] }],
            Skins =
            [
                one.Skins[0],
                new ModelSkin { Joints = [2], InverseBindMatrices = [Matrix4x4.CreateTranslation(-Vector3.UnitY)] },
            ],
        };

        PolygonMesh mesh = PolygonModel.Open(model);

        mesh.Check();
        Assert.Equal(["hip", "knee"], mesh.Skin!.Bones.Select(bone => bone.Name));
        Dictionary<float, JointInfluences> byPlace = mesh
            .Points.ToArray()
            .Zip(mesh.Skin.Weights.ToArray())
            .Where(pair => pair.First.X >= 5)
            .ToDictionary(pair => pair.First.X + (10 * pair.First.Z), pair => pair.Second);
        Assert.Equal(6, byPlace.Count);
        Assert.All(byPlace.Values, at => Assert.Equal((1, 1f), (at.Joint0, at.Weights.X)));
    }

    [Fact]
    public void ApartKeepsTheVerticesOfTheFile_AndWithoutItTheyBecomeOnePoint_WithTheMeanOfTheirWeights()
    {
        // Two triangles side by side whose shared edge the file has twice, with other weights on each side.
        var seam = new MeshPrimitive
        {
            Positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0) },
            Indices = new uint[] { 0, 1, 2, 3, 4, 5 },
            Influences = new[] { Whole(0), Whole(0), Whole(0), Whole(1), Whole(1), Whole(0) },
        };
        Model model = Doll(NodeTransform.Identity, NodeTransform.Identity, shape: seam);

        PolygonMesh apart = PolygonModel.Open(model, options: new PolygonModelOptions { Apart = true });
        PolygonMesh joined = PolygonModel.Open(model);
        PolygonMesh byWeights = PolygonModel.Open(model, options: new PolygonModelOptions { ApartByWeights = true });

        apart.Check();
        Assert.Equal(6, apart.Points.Length);
        Assert.Equal([0, 1, 2, 3, 4, 5], apart.Corners.ToArray());
        Assert.Equal([0, 0, 0, 1, 1, 0], apart.Skin!.Weights.ToArray().Select(at => (int)at.Joint0));
        joined.Check();
        Assert.Equal(4, joined.Points.Length);
        Assert.Equal(new JointInfluences(0, 1, 0, 0, new Vector4(.5f, .5f, 0, 0)), joined.Skin!.Weights.Span[1]);
        Assert.Equal(Whole(0), joined.Skin.Weights.Span[2]);

        // The corner whose weights are the same on both sides is one point, the other stays two.
        byWeights.Check();
        Assert.Equal([0, 1, 2, 3, 4, 2], byWeights.Corners.ToArray());
        Assert.Equal([Whole(0), Whole(0), Whole(0), Whole(1), Whole(1)], byWeights.Skin!.Weights.ToArray());
    }

    [Fact]
    public void MeshesNamedInLeave_StayOut_ByTheNameOfTheirNodeOrTheirOwn()
    {
        var model = new Model
        {
            Nodes =
            [
                new ModelNode { Name = "body", Mesh = 0 },
                new ModelNode { Name = "gun", Mesh = 1 },
                new ModelNode { Mesh = 2 },
            ],
            SceneRoots = [0, 1, 2],
            Meshes =
            [
                new ModelMesh { Primitives = [Shape([])] },
                new ModelMesh { Primitives = [Shape([], new Vector3(5, 0, 0))] },
                new ModelMesh { Name = "chip", Primitives = [Shape([], new Vector3(9, 0, 0))] },
            ],
        };

        PolygonMesh mesh = PolygonModel.Open(model, options: new PolygonModelOptions { Leave = ["gun", "chip"] });

        Assert.Equal(1, mesh.TriangleCount);
        Assert.Null(mesh.Skin);
        MalformedFileException wrong = Assert.Throws<MalformedFileException>(() =>
            PolygonModel.Open(model, options: new PolygonModelOptions { Leave = ["sword"] })
        );
        Assert.Contains("'sword'", wrong.Message);
        Assert.Throws<MalformedFileException>(() =>
            PolygonModel.Open(model, options: new PolygonModelOptions { Leave = ["body", "gun", "chip"] })
        );
    }

    [Fact]
    public void BonesOfOneName_GetNamesOfTheirOwn_AndMoreThanAllowedAreRefused()
    {
        Model model = Doll(NodeTransform.Identity, NodeTransform.Identity, knee: "hip");

        Assert.Equal(["hip", "hip.1"], PolygonModel.Open(model).Skin!.Bones.Select(bone => bone.Name));
        ModelLimitExceededException refused = Assert.Throws<ModelLimitExceededException>(() =>
            PolygonModel.Open(model, limits: new PolygonLimits { MaxBones = 1 })
        );
        Assert.Contains("bones", refused.Message);
    }

    [Fact]
    public void ABoneThatIsNowhere_IsRefused_AndWeightsBelowNoneCountForNothing()
    {
        Model far = Doll(NodeTransform.Identity, NodeTransform.Identity with { Translation = new Vector3(2e6f, 0, 0) });
        Assert.Throws<MalformedFileException>(() => PolygonModel.Open(far));

        var odd = new JointInfluences(0, 1, 1, 0, new Vector4(-1, .5f, 1.5f, 0));
        Model model = Doll(NodeTransform.Identity, NodeTransform.Identity, shape: Shape([odd, Whole(0), Whole(0)]));

        PolygonMesh mesh = PolygonModel.Open(model);

        mesh.Check();
        Assert.Contains(Whole(1), mesh.Skin!.Weights.ToArray());
    }

    public static TheoryData<string, PolygonBone[], JointInfluences> Wrong =>
        new()
        {
            { "one bone at least", [], default },
            { "no name", [Bone("a"), Bone("a")], default },
            { "no name", [Bone("")], default },
            { "not there", [Bone("a", 1)], default },
            { "not there", [Bone("a", -2)], default },
            { "over its parents", [Bone("root"), Bone("a", 2), Bone("b", 1)], default },
            { "over its parents", [Bone("a", 0)], default },
            { "nowhere", [Bone("a") with { Place = new Vector3(0, float.NaN, 0) }], default },
            { "nowhere", [Bone("a") with { Place = new Vector3(0, -2e6f, 0) }], default },
            { "turn", [Bone("a") with { Turn = default }], default },
            { "turn", [Bone("a") with { Turn = new Quaternion(float.NaN, 0, 0, 1) }], default },
            { "sum to 1", [Bone("a")], new JointInfluences(0, 0, 0, 0, new Vector4(.5f, 0, 0, 0)) },
            { "no number", [Bone("a")], new JointInfluences(0, 0, 0, 0, new Vector4(float.NaN, 0, 0, 0)) },
            { "no number", [Bone("a")], new JointInfluences(0, 0, 0, 0, new Vector4(2, -1, 0, 0)) },
            { "no number", [Bone("a")], new JointInfluences(0, 0, 0, 0, new Vector4(1, 1, 0, 0)) },
            { "bone that is not there", [Bone("a")], new JointInfluences(0, 1, 0, 0, new Vector4(.5f, .5f, 0, 0)) },
        };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void WrongBonesAndWeights_AreRefused(string says, PolygonBone[] bones, JointInfluences weights)
    {
        PolygonMesh mesh = Skinned(bones, [weights, weights, weights]);

        Assert.Contains(says, Assert.Throws<ArgumentException>(mesh.Check).Message);
    }

    [Fact]
    public void WeightsForOtherPoints_AreRefused_AndAPointThatNoBoneMovesIsAllowed()
    {
        Assert.Contains("3 points", Assert.Throws<ArgumentException>(Skinned([Bone("a")], [Whole(0)]).Check).Message);

        PolygonMesh loose = Skinned([Bone("a")], [Whole(0), default, default]);

        loose.Check();
        Assert.Equal(2, loose.Skin!.Unweighted);
    }

    private static readonly Vector3[] Corner = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)];

    private static PolygonBone Bone(string name, int parent = -1) => new(name, parent, Vector3.Zero, Quaternion.Identity);

    private static JointInfluences Whole(ushort bone) => new(bone, 0, 0, 0, new Vector4(1, 0, 0, 0));

    private static PolygonMesh Skinned(PolygonBone[] bones, JointInfluences[] weights) =>
        new()
        {
            Name = "mesh",
            Points = Corner,
            Sizes = new[] { 3 },
            Corners = new[] { 0, 1, 2 },
            Materials = [new PolygonMaterial("a", Vector3.One)],
            Skin = new PolygonSkin { Bones = bones, Weights = weights },
        };

    private static MeshPrimitive Shape(JointInfluences[] weights, Vector3 at = default) =>
        new()
        {
            Positions = Array.ConvertAll(Corner, p => p + at),
            Indices = new uint[] { 0, 1, 2 },
            Influences = weights,
        };

    /// <summary>A triangle on a hip and a knee under it, bound as it is at rest, under a node that places all.</summary>
    private static Model Doll(
        NodeTransform hip,
        NodeTransform kneeAt,
        Matrix4x4? above = null,
        MeshPrimitive? shape = null,
        string knee = "knee"
    )
    {
        // Bound in the space under `above`, as a scene that was scaled afterwards has it.
        Matrix4x4 hipWorld = hip.ToMatrix();
        Matrix4x4 kneeWorld = kneeAt.ToMatrix() * hipWorld;
        Assert.True(Matrix4x4.Invert(hipWorld, out Matrix4x4 hipBack) & Matrix4x4.Invert(kneeWorld, out Matrix4x4 kneeBack));
        return new Model
        {
            Nodes =
            [
                new ModelNode
                {
                    Name = "above",
                    Children = [1],
                    LocalTransform = above ?? Matrix4x4.Identity,
                },
                new ModelNode
                {
                    Name = "hip",
                    Parent = 0,
                    Children = [2],
                    LocalTransform = hip.ToMatrix(),
                    Rest = hip,
                },
                new ModelNode
                {
                    Name = knee,
                    Parent = 1,
                    LocalTransform = kneeAt.ToMatrix(),
                    Rest = kneeAt,
                },
                new ModelNode { Mesh = 0, Skin = 0 },
            ],
            SceneRoots = [0, 3],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        shape ?? Shape([Whole(0), Whole(1), new JointInfluences(0, 1, 0, 0, new Vector4(.75f, .25f, 0, 0))]),
                    ],
                },
            ],
            Skins = [new ModelSkin { Joints = [1, 2], InverseBindMatrices = [hipBack, kneeBack] }],
        };
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} expected, {actual} is there");

    private static void Near(Vector3[] expected, Vector3[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Near(expected[i], actual[i]);
    }
}
