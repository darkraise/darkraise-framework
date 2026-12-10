using System.Numerics;
using Darkraise.Models;
using static Darkraise.Tests.Models.FbxRecord;
using static Darkraise.Tests.Models.FbxTestFiles;

namespace Darkraise.Tests.Models;

public sealed class FbxAnimationTests
{
    private const int Linear = 0x4;
    private const int Held = 0x2;
    private const int HeldNext = 0x102;
    private const int CubicUser = 0x408;

    [Fact]
    public void ASkin_HasAJointPerCluster_WithItsStoredTransformAsTheInverseBind_AndNormalisedWeights()
    {
        byte[] file = Scene(
            [
                Model(1, "Body"),
                Mesh(2, "Body", QuadVertices, [0, 1, 2, ~3]),
                Model(3, "Hip", "LimbNode"),
                Model(4, "Knee", "LimbNode", Vector("Lcl Translation", 0, 1, 0)),
                new FbxRecord("Deformer", 10L, "Skin\0\u0001Deformer", "Skin"),
                Cluster(11, [0, 1, 2, 3], [1, 1, 0.25, 0.5], TranslationMatrix(0, 0, 0), TranslationMatrix(0, 0, 0)),
                Cluster(12, [2, 3], [0.75, 0.5], TranslationMatrix(0, -1, 0), TranslationMatrix(0, 1, 0)),
            ],
            [
                (1, 0, null),
                (2, 1, null),
                (3, 0, null),
                (4, 3, null),
                (10, 2, null),
                (11, 10, null),
                (12, 10, null),
                (3, 11, null),
                (4, 12, null),
            ]
        );

        Model model = FbxReaderTests.Read(file);

        ModelSkin skin = Assert.Single(model.Skins);
        Assert.Equal([1, 2], skin.Joints);
        AssertNear(new Vector3(0, -1, 0), Vector3.Transform(Vector3.Zero, skin.InverseBindMatrices[1]));
        Assert.Equal(0, model.Nodes[0].Skin);
        MeshPrimitive primitive = model.Meshes[0].Primitives[0];
        JointInfluences top = primitive.Influences.Span[2];
        Assert.Equal((0, 1), (top.Joint0, top.Joint1));
        AssertNear(new Vector4(0.25f, 0.75f, 0, 0), top.Weights);
        Assert.Empty(model.Report.Notes);
    }

    [Fact]
    public void AControlPointNoClusterWeighs_FollowsTheMeshesNode()
    {
        byte[] file = Scene(
            [
                Model(1, "Body", "Mesh", Vector("Lcl Translation", 5, 0, 0)),
                Mesh(2, "Body", QuadVertices, [0, 1, 2, ~3]),
                Model(3, "Hip", "LimbNode"),
                new FbxRecord("Deformer", 10L, "Skin\0\u0001Deformer", "Skin"),
                Cluster(11, [0, 1], [1, 1], TranslationMatrix(5, 0, 0), TranslationMatrix(0, 0, 0)),
            ],
            [(1, 0, null), (2, 1, null), (3, 0, null), (10, 2, null), (11, 10, null), (3, 11, null)]
        );

        Model model = FbxReaderTests.Read(file);

        ModelSkin skin = Assert.Single(model.Skins);
        Assert.Equal([1, 0], skin.Joints);
        Assert.Equal(Matrix4x4.Identity, skin.InverseBindMatrices[1]);
        Vector3[] deformed = Deform(model, null, 0);
        AssertNear(new Vector3(5, 0, 0), deformed[0]);
        AssertNear(new Vector3(6, 1, 0), deformed[2]);
    }

    [Fact]
    public void MoreThanFourWeights_KeepTheStrongestFour_AndAreReported()
    {
        FbxRecord[] bones = [.. Enumerable.Range(0, 5).Select(i => Model(3 + i, $"Bone{i}", "LimbNode"))];
        FbxRecord[] clusters =
        [
            .. Enumerable
                .Range(0, 5)
                .Select(i => Cluster(20 + i, [0], [0.1 * (i + 1)], TranslationMatrix(0, 0, 0), TranslationMatrix(0, 0, 0))),
        ];
        byte[] file = Scene(
            [
                Model(1, "Body"),
                Mesh(2, "Body", QuadVertices, [0, 1, 2, ~3]),
                .. bones,
                new FbxRecord("Deformer", 10L, "Skin\0\u0001Deformer", "Skin"),
                .. clusters,
            ],
            [
                (1, 0, null),
                (2, 1, null),
                (10, 2, null),
                .. Enumerable.Range(0, 5).Select(i => ((long)(3 + i), 0L, (string?)null)),
                .. Enumerable.Range(0, 5).Select(i => ((long)(20 + i), 10L, (string?)null)),
                .. Enumerable.Range(0, 5).Select(i => ((long)(3 + i), (long)(20 + i), (string?)null)),
            ]
        );

        Model model = FbxReaderTests.Read(file);

        JointInfluences first = model.Meshes[0].Primitives[0].Influences.Span[0];
        Assert.DoesNotContain(
            (ushort)0,
            new[] { first.Joint0, first.Joint1, first.Joint2, first.Joint3 }.Where((_, i) => first.Weights[i] > 0)
        );
        Assert.Equal(1f, first.Weights.X + first.Weights.Y + first.Weights.Z + first.Weights.W, 5);
        Assert.Contains(model.Report.Notes, note => note.Kind == ModelLoadNoteKind.ReducedInfluences);
    }

    [Fact]
    public void ALinearCurve_MovesTheNode_FromTheStacksStart()
    {
        Model model = FbxReaderTests.Read(Animated(Curve(103, [2, 3], [0, 10], [Linear, Linear], new float[8])));

        ModelAnimation clip = Assert.Single(model.Animations);
        Assert.Equal("Take", clip.Name);
        Assert.Equal(1, clip.Duration, 4);
        Assert.Equal(5, TranslationX(model, 0.5f), 3);
        Assert.Equal(10, TranslationX(model, 2f), 3);
    }

    [Fact]
    public void AHeldKey_KeepsItsValue_OrTheNextOnesWhenFlaggedSo()
    {
        Model held = FbxReaderTests.Read(Animated(Curve(103, [0, 1], [3, 7], [Held, Held], new float[8])));
        Model next = FbxReaderTests.Read(Animated(Curve(103, [0, 1], [3, 7], [HeldNext, HeldNext], new float[8])));

        Assert.Equal(3, TranslationX(held, 0.99f), 3);
        Assert.Equal(7, TranslationX(held, 1f), 3);
        Assert.Equal(7, TranslationX(next, 0.5f), 3);
    }

    [Fact]
    public void ACubicKey_FollowsItsBezierSegment()
    {
        // Flat tangents at both ends: the inner control points are at 0 and 1, so at u = 0.3 the value is 0.216.
        Model model = FbxReaderTests.Read(Animated(Curve(103, [0, 1], [0, 1], [CubicUser, CubicUser], new float[8])));

        Assert.Equal(0.216f, TranslationX(model, 0.3f), 4);
        Assert.Equal(0.5f, TranslationX(model, 0.5f), 4);
    }

    [Fact]
    public void ACubicKeysSlopes_ShapeTheSegment()
    {
        // A right slope of 3 per second at the first key and a next-left slope of 3 at the second: a straight line.
        Model model = FbxReaderTests.Read(Animated(Curve(103, [0, 1], [0, 3], [CubicUser, CubicUser], [3, 3, 0, 0, 0, 0, 0, 0])));

        Assert.Equal(0.9f, TranslationX(model, 0.3f), 3);
    }

    [Theory]
    [InlineData(1, 100, 10)] // an override layer at full weight replaces the base
    [InlineData(1, 50, 6)] // half way from the base's 2 to its 10
    [InlineData(0, 50, 7)] // an additive layer adds half its 10 to the base's 2
    public void Layers_BlendByModeAndWeight(int mode, double weight, float expected)
    {
        byte[] file = Scene(
            [
                Model(1, "Mover", "Null"),
                Stack(100, "Take"),
                AnimationLayer(101, "Base"),
                CurveNode(102, "T", 0, 0, 0),
                Curve(103, [0, 1], [2, 2], [Linear, Linear], new float[8]),
                AnimationLayer(111, "Over", Number("Weight", weight), Integer("BlendMode", mode)),
                CurveNode(112, "T", 0, 0, 0),
                Curve(113, [0, 1], [10, 10], [Linear, Linear], new float[8]),
                AnimationLayer(121, "Muted", Integer("Mute", 1), Integer("BlendMode", 1)),
                CurveNode(122, "T", 0, 0, 0),
                Curve(123, [0, 1], [99, 99], [Linear, Linear], new float[8]),
            ],
            [
                (1, 0, null),
                (101, 100, null),
                (111, 100, null),
                (121, 100, null),
                (102, 101, null),
                (112, 111, null),
                (122, 121, null),
                (102, 1, "Lcl Translation"),
                (112, 1, "Lcl Translation"),
                (122, 1, "Lcl Translation"),
                (103, 102, "d|X"),
                (113, 112, "d|X"),
                (123, 122, "d|X"),
            ]
        );

        Assert.Equal(expected, TranslationX(FbxReaderTests.Read(file), 0.5f), 3);
    }

    [Fact]
    public void AnAnimatedRotation_TurnsAboutTheNodesPivot()
    {
        byte[] file = Scene(
            [
                Model(1, "Door", "Null", Vector("RotationPivot", 1, 0, 0)),
                Stack(100, "Swing"),
                AnimationLayer(101, "Base"),
                CurveNode(102, "R", 0, 0, 0),
                Curve(103, [0, 1], [0, 90], [Linear, Linear], new float[8]),
            ],
            [(1, 0, null), (101, 100, null), (102, 101, null), (102, 1, "Lcl Rotation"), (103, 102, "d|Z")]
        );

        Model model = FbxReaderTests.Read(file);

        var local = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, model.Animations[0], 1, local);
        AssertNear(new Vector3(1, -1, 0), Vector3.Transform(Vector3.Zero, local[0]));
        Assert.NotNull(model.Nodes[0].Rest);
    }

    private static byte[] Animated(FbxRecord curve) =>
        Scene(
            [Model(1, "Mover", "Null"), Stack(100, "Take"), AnimationLayer(101, "Base"), CurveNode(102, "T", 0, 0, 0), curve],
            [
                (1, 0, null),
                (101, 100, null),
                (102, 101, null),
                (102, 1, "Lcl Translation"),
                (curve.Properties[0] is long id ? id : 0, 102, "d|X"),
            ]
        );

    private static float TranslationX(Model model, float time)
    {
        var local = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, model.Animations[0], time, local);
        return local[0].Translation.X;
    }

    private static Vector3[] Deform(Model model, ModelAnimation? clip, float time)
    {
        var local = new Matrix4x4[model.Nodes.Count];
        var world = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, clip, time, local);
        ModelPose.World(model, local, world);
        ModelSkin skin = model.Skins[0];
        var joints = new Matrix4x4[skin.Joints.Count];
        ModelPose.JointMatrices(skin, world, joints);
        MeshPrimitive primitive = model.Meshes[0].Primitives[0];
        var positions = new Vector3[primitive.Positions.Length];
        ModelPose.Deform(primitive, joints, positions, []);
        return positions;
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");

    private static void AssertNear(Vector4 expected, Vector4 actual) =>
        Assert.True(Vector4.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");
}
