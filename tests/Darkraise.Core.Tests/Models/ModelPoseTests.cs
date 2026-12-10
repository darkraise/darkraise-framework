using System.Numerics;
using Darkraise.Models;

namespace Darkraise.Tests.Models;

public sealed class ModelPoseTests
{
    private static readonly Quaternion Quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);

    // Node 0 is a matrix node no channel moves; node 1 has a rest pose its channels replace part by part.
    private static Model Rig(params AnimationChannel[] channels) =>
        new()
        {
            Nodes =
            [
                new ModelNode { LocalTransform = Matrix4x4.CreateTranslation(5, 0, 0), Children = [1] },
                new ModelNode
                {
                    Parent = 0,
                    Rest = new NodeTransform(new Vector3(0, 1, 0), Quaternion.Identity, new Vector3(2, 2, 2)),
                    LocalTransform = new NodeTransform(
                        new Vector3(0, 1, 0),
                        Quaternion.Identity,
                        new Vector3(2, 2, 2)
                    ).ToMatrix(),
                },
            ],
            Animations = [new ModelAnimation { Channels = channels }],
        };

    private static AnimationChannel Channel(
        AnimationPath path,
        AnimationInterpolation interpolation,
        float[] times,
        float[] values
    ) =>
        new()
        {
            Node = 1,
            Path = path,
            Interpolation = interpolation,
            Times = times,
            Values = values,
        };

    private static NodeTransform Sampled(Model model, float time)
    {
        var local = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, model.Animations[0], time, local);
        Assert.Equal(model.Nodes[0].LocalTransform, local[0]);
        Assert.True(Matrix4x4.Decompose(local[1], out Vector3 scale, out Quaternion rotation, out Vector3 translation));
        return new NodeTransform(translation, rotation, scale);
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"expected {expected}, got {actual}");

    private static void Near(Quaternion expected, Quaternion actual) =>
        Assert.True(MathF.Abs(Quaternion.Dot(expected, actual)) > 1 - 1e-6f, $"expected {expected}, got {actual}");

    [Theory]
    [InlineData(-1f, 0f)]
    [InlineData(0f, 0f)]
    [InlineData(0.5f, 2f)]
    [InlineData(1f, 4f)]
    [InlineData(3f, 4f)]
    public void ALinearTranslation_MovesBetweenKeys_AndHoldsTheEndsOutsideThem(float time, float x)
    {
        Model model = Rig(Channel(AnimationPath.Translation, AnimationInterpolation.Linear, [0, 1], [0, 0, 0, 4, 0, 0]));

        NodeTransform pose = Sampled(model, time);

        Near(new Vector3(x, 0, 0), pose.Translation);
        Near(new Vector3(2, 2, 2), pose.Scale);
    }

    [Theory]
    [InlineData(0.99f, 1f)]
    [InlineData(1f, 3f)]
    [InlineData(1.5f, 3f)]
    public void AStepScale_HoldsTheEarlierKey(float time, float scale)
    {
        Model model = Rig(Channel(AnimationPath.Scale, AnimationInterpolation.Step, [0, 1, 2], [1, 1, 1, 3, 3, 3, 5, 5, 5]));

        Near(new Vector3(scale), Sampled(model, time).Scale);
    }

    [Fact]
    public void ALinearRotation_TurnsAlongTheShortestArc()
    {
        // The second key is the same rotation negated: the shortest arc from the first is no turn at all on the way.
        Quaternion negated = Quaternion.Negate(Quarter);
        Model model = Rig(
            Channel(
                AnimationPath.Rotation,
                AnimationInterpolation.Linear,
                [0, 1, 2],
                [0, 0, 0, 1, Quarter.X, Quarter.Y, Quarter.Z, Quarter.W, negated.X, negated.Y, negated.Z, negated.W]
            )
        );

        Near(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4), Sampled(model, 0.5f).Rotation);
        Near(Quarter, Sampled(model, 1.5f).Rotation);
        Near(new Vector3(0, 1, 0), Sampled(model, 0.5f).Translation);
    }

    [Theory]
    [InlineData(0f, 0f, 0.5f)]
    [InlineData(1f, 0f, 0.75f)]
    [InlineData(0f, 1f, 0.25f)]
    public void ACubicSpline_FollowsTheHermiteCurve_ItsTangentsScaledByTheKeyGap(float outTangent, float inTangent, float x)
    {
        // Keys at 0 and 2 with values 0 and 1; halfway the basis weights are 0.5 for both values, 0.125 for the first
        // key's out-tangent and -0.125 for the second key's in-tangent, each tangent times the 2-second gap.
        Model model = Rig(
            Channel(
                AnimationPath.Translation,
                AnimationInterpolation.CubicSpline,
                [0, 2],
                [0, 0, 0, 0, 0, 0, outTangent, 0, 0, inTangent, 0, 0, 1, 0, 0, 0, 0, 0]
            )
        );

        Near(new Vector3(x, 0, 0), Sampled(model, 1).Translation);
    }

    [Fact]
    public void ACubicRotation_IsNormalised()
    {
        Model model = Rig(
            Channel(
                AnimationPath.Rotation,
                AnimationInterpolation.CubicSpline,
                [0, 1],
                [0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, Quarter.X, Quarter.Y, Quarter.Z, Quarter.W, 0, 0, 0, 0]
            )
        );

        var local = new Matrix4x4[2];
        ModelPose.Sample(model, model.Animations[0], 0.5f, local);
        Assert.True(Matrix4x4.Decompose(local[1], out Vector3 scale, out _, out _));
        Near(new Vector3(2, 2, 2), scale);
    }

    [Fact]
    public void WithoutAClip_EveryNodeKeepsItsTransform()
    {
        Model model = Rig();
        var local = new Matrix4x4[2];

        ModelPose.Sample(model, null, 3, local);

        Assert.Equal([model.Nodes[0].LocalTransform, model.Nodes[1].LocalTransform], local);
    }

    [Fact]
    public void World_ComposesEachNodeWithItsAncestors_WhateverTheirOrder()
    {
        var model = new Model
        {
            Nodes =
            [
                new ModelNode { Parent = 1, LocalTransform = Matrix4x4.CreateTranslation(0, 0, 1) },
                new ModelNode
                {
                    Parent = 2,
                    Children = [0],
                    LocalTransform = Matrix4x4.CreateTranslation(0, 1, 0),
                },
                new ModelNode { Children = [1], LocalTransform = Matrix4x4.CreateTranslation(1, 0, 0) },
            ],
        };
        Matrix4x4[] local = [.. model.Nodes.Select(node => node.LocalTransform)];
        var world = new Matrix4x4[3];

        ModelPose.World(model, local, world);

        Assert.Equal(model.WorldTransform(0), world[0]);
        Assert.Equal(Matrix4x4.CreateTranslation(1, 1, 1), world[0]);
        Assert.Equal(Matrix4x4.CreateTranslation(1, 0, 0), world[2]);
    }

    [Fact]
    public void Deform_BlendsEachVertexByItsJointsMatrices_AndRenormalisesItsNormal()
    {
        var skin = new ModelSkin
        {
            Joints = [0, 1],
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(-1, 0, 0)],
        };
        Matrix4x4[] world = [Matrix4x4.Identity, Matrix4x4.CreateFromQuaternion(Quarter) * Matrix4x4.CreateTranslation(1, 0, 0)];
        var joints = new Matrix4x4[2];
        ModelPose.JointMatrices(skin, world, joints);
        var primitive = new MeshPrimitive
        {
            Positions = new[] { new Vector3(2, 0, 0), new Vector3(2, 0, 0), new Vector3(1, 0, 0) },
            Normals = new[] { Vector3.UnitX, Vector3.UnitX, Vector3.UnitX },
            Indices = new uint[] { 0, 1, 2 },
            Influences = new[]
            {
                new JointInfluences(1, 0, 0, 0, new Vector4(1, 0, 0, 0)),
                new JointInfluences(0, 1, 0, 0, new Vector4(0.5f, 0.5f, 0, 0)),
                new JointInfluences(0, 0, 0, 0, new Vector4(1, 0, 0, 0)),
            },
        };
        var positions = new Vector3[3];
        var normals = new Vector3[3];

        ModelPose.Deform(primitive, joints, positions, normals);

        Near(new Vector3(1, 1, 0), positions[0]);
        Near(Vector3.UnitY, normals[0]);
        Near(new Vector3(1.5f, 0.5f, 0), positions[1]);
        Near(Vector3.Normalize(new Vector3(1, 1, 0)), normals[1]);
        Near(new Vector3(1, 0, 0), positions[2]);
    }

    [Fact]
    public void Sample_AllocatesNothing_SoEveryFrameCanPose()
    {
        Model model = Rig(
            Channel(AnimationPath.Translation, AnimationInterpolation.Linear, [0, 1], [0, 0, 0, 4, 0, 0]),
            Channel(AnimationPath.Scale, AnimationInterpolation.Step, [0, 1], [1, 1, 1, 3, 3, 3])
        );
        var local = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, model.Animations[0], 0.5f, local);

        long before = GC.GetAllocatedBytesForCurrentThread();
        ModelPose.Sample(model, model.Animations[0], 0.75f, local);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(Matrix4x4.Decompose(local[1], out Vector3 scale, out _, out Vector3 translation));
        Near(new Vector3(3, 0, 0), translation);
        Near(new Vector3(1, 1, 1), scale);
    }
}
