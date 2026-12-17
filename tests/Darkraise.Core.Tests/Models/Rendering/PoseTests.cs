using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

public sealed class PoseTests
{
    private static readonly Vector3[] Corners = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];

    // Node 1 places the triangle under node 0, 5 units up, and is moved by the clip along X from 0 to 4 over a second.
    private static Model Moving() =>
        new()
        {
            Meshes = [Triangle(influences: false)],
            Nodes =
            [
                new ModelNode { Children = [1], LocalTransform = Matrix4x4.CreateTranslation(0, 5, 0) },
                new ModelNode
                {
                    Parent = 0,
                    Mesh = 0,
                    Rest = NodeTransform.Identity,
                    LocalTransform = Matrix4x4.Identity,
                },
            ],
            Animations =
            [
                new ModelAnimation
                {
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Node = 1,
                            Path = AnimationPath.Translation,
                            Interpolation = AnimationInterpolation.Linear,
                            Times = new float[] { 0, 1 },
                            Values = new float[] { 0, 0, 0, 4, 0, 0 },
                        },
                    ],
                },
            ],
        };

    // Node 0 holds the skinned mesh 10 units along X, which skinning ignores; node 1 is the only joint, 2 units up at
    // rest, its inverse bind matrix the identity; the clip turns it a quarter about Z.
    private static Model Skinned()
    {
        var rest = new NodeTransform(new Vector3(0, 2, 0), Quaternion.Identity, Vector3.One);
        Quaternion quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        return new Model
        {
            Meshes = [Triangle(influences: true)],
            Skins = [new ModelSkin { Joints = [1], InverseBindMatrices = [Matrix4x4.Identity] }],
            Nodes =
            [
                new ModelNode
                {
                    Mesh = 0,
                    Skin = 0,
                    LocalTransform = Matrix4x4.CreateTranslation(10, 0, 0),
                },
                new ModelNode { Rest = rest, LocalTransform = rest.ToMatrix() },
            ],
            Animations =
            [
                new ModelAnimation
                {
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Node = 1,
                            Path = AnimationPath.Rotation,
                            Interpolation = AnimationInterpolation.Step,
                            Times = new float[] { 0, 1 },
                            Values = new float[] { 0, 0, 0, 1, quarter.X, quarter.Y, quarter.Z, quarter.W },
                        },
                    ],
                },
            ],
        };
    }

    private static ModelMesh Triangle(bool influences) =>
        new()
        {
            Primitives =
            [
                new MeshPrimitive
                {
                    Positions = Corners,
                    Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
                    Influences = influences
                        ? Enumerable.Repeat(new JointInfluences(0, 0, 0, 0, new Vector4(1, 0, 0, 0)), 3).ToArray()
                        : default,
                    Indices = new uint[] { 0, 1, 2 },
                },
            ],
        };

    private static Matrix4x4[] WorldAt(Model model, float time)
    {
        var local = new Matrix4x4[model.Nodes.Count];
        var world = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, model.Animations[0], time, local);
        ModelPose.World(model, local, world);
        return world;
    }

    private static void Near(ReadOnlySpan<Vector3> expected, ReadOnlySpan<Vector3> actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(Vector3.Distance(expected[i], actual[i]) < 1e-5f, $"vertex {i}: expected {expected[i]}, got {actual[i]}");
    }

    [Fact]
    public void Pose_MovesAMeshWithItsNode_AndKeepsTheRestBounds()
    {
        Model model = Moving();
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(model);
        ModelBounds rest = prepared.Bounds;

        prepared.Pose(WorldAt(model, 0.5f));

        RenderScene scene = RenderScene.Of(prepared);
        Near([new(2, 5, 0), new(3, 5, 0), new(2, 6, 0)], scene.Positions.Span);
        Near([Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], scene.Normals.Span);
        Assert.Equal(rest, prepared.Bounds);
    }

    [Fact]
    public void Prepare_DrawsASkinnedPrimitiveByItsJointsAtRest_NotByItsNode()
    {
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(Skinned());

        Near([new(0, 2, 0), new(1, 2, 0), new(0, 3, 0)], RenderScene.Of(prepared).Positions.Span);
    }

    [Fact]
    public void Pose_DeformsASkinnedPrimitiveByItsJoints()
    {
        Model model = Skinned();
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(model);

        prepared.Pose(WorldAt(model, 1));

        RenderScene scene = RenderScene.Of(prepared);
        Near([new(0, 2, 0), new(0, 3, 0), new(-1, 2, 0)], scene.Positions.Span);
        Near([Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], scene.Normals.Span);
    }

    [Fact]
    public void Pose_ReturnsToTheRestPose()
    {
        Model model = Moving();
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(model);

        prepared.Pose(WorldAt(model, 1));
        prepared.Pose(WorldAt(model, 0));

        Near([new(0, 5, 0), new(1, 5, 0), new(0, 6, 0)], RenderScene.Of(prepared).Positions.Span);
    }

    [Fact]
    public void Pose_RefusesFewerTransformsThanNodes()
    {
        Model model = Skinned();
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(model);

        Assert.Throws<ArgumentOutOfRangeException>(() => prepared.Pose(new Matrix4x4[1]));
    }
}
