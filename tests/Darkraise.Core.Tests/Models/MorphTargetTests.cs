using System.Numerics;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Rendering;
using static Darkraise.Tests.Models.FbxTestFiles;

namespace Darkraise.Tests.Models;

public sealed class MorphTargetTests
{
    private static readonly Vector3[] Corners = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];

    private static readonly Vector3[] Up = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ];

    // One triangle facing +Z: "Lift" raises vertex 2 by 2 along Z, "Lean" moves vertex 1 by 1 along Y and turns every
    // normal towards +X.
    private static MeshPrimitive Triangle(JointInfluences[]? influences = null) =>
        new()
        {
            Positions = Corners,
            Normals = Up,
            Indices = new uint[] { 0, 1, 2 },
            Influences = influences ?? [],
            Targets =
            [
                new MorphTarget { PositionDeltas = new Vector3[] { default, default, new(0, 0, 2) } },
                new MorphTarget
                {
                    PositionDeltas = new Vector3[] { default, new(0, 1, 0), default },
                    NormalDeltas = new Vector3[] { Vector3.UnitX, Vector3.UnitX, Vector3.UnitX },
                },
            ],
        };

    private static Model Morphing(params AnimationChannel[] channels) =>
        new()
        {
            Nodes = [new ModelNode { Mesh = 0, Rest = NodeTransform.Identity }],
            SceneRoots = [0],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives = [Triangle()],
                    TargetNames = ["Lift", "Lean"],
                    Weights = [0.25f, 0],
                },
            ],
            Animations = channels.Length == 0 ? [] : [new ModelAnimation { Name = "morph", Channels = channels }],
        };

    private static AnimationChannel Weights(AnimationInterpolation interpolation, float[] times, float[] values) =>
        new()
        {
            Node = 0,
            Path = AnimationPath.Weights,
            Interpolation = interpolation,
            Times = times,
            Values = values,
        };

    private static Model RoundTrip(Model model)
    {
        using var output = new MemoryStream();
        Assert.Empty(GlbWriter.Write(model, output).Notes);
        using IByteSource source = ByteSource.FromMemory(output.ToArray());
        return new GltfReader().Read(source, ModelReadOptions.Default);
    }

    [Fact]
    public void Glb_RoundTripsTargetsNamesWeightsAndWeightsChannels()
    {
        Model model = Morphing(
            Weights(AnimationInterpolation.Linear, [0, 2], [0, 0, 1, 0.5f]),
            Weights(AnimationInterpolation.CubicSpline, [0, 1], [0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0])
        );

        Model read = RoundTrip(model);

        ModelMesh mesh = Assert.Single(read.Meshes);
        Assert.Empty(read.Report.Notes);
        Assert.Equal(2, mesh.TargetCount);
        Assert.Equal(["Lift", "Lean"], mesh.TargetNames);
        Assert.Equal([0.25f, 0f], mesh.Weights);
        Assert.Equal(1, mesh.TargetIndex("Lean"));
        MeshPrimitive expected = model.Meshes[0].Primitives[0];
        MeshPrimitive primitive = Assert.Single(mesh.Primitives);
        for (int t = 0; t < 2; t++)
        {
            Assert.Equal(expected.Targets[t].PositionDeltas.ToArray(), primitive.Targets[t].PositionDeltas.ToArray());
            Assert.Equal(expected.Targets[t].NormalDeltas.ToArray(), primitive.Targets[t].NormalDeltas.ToArray());
            Assert.True(primitive.Targets[t].TangentDeltas.IsEmpty);
        }

        IReadOnlyList<AnimationChannel> channels = Assert.Single(read.Animations).Channels;
        Assert.Equal(2, channels.Count);
        for (int c = 0; c < 2; c++)
        {
            AnimationChannel written = model.Animations[0].Channels[c];
            AnimationChannel channel = channels[c];
            Assert.Equal((0, AnimationPath.Weights, written.Interpolation), (channel.Node, channel.Path, channel.Interpolation));
            Assert.Equal(written.Times.ToArray(), channel.Times.ToArray());
            Assert.Equal(written.Values.ToArray(), channel.Values.ToArray());
        }
    }

    [Fact]
    public void GlbWriter_RefusesAWeightsChannelThatDoesNotMatchTheMeshsTargets()
    {
        Model model = Morphing(Weights(AnimationInterpolation.Linear, [0, 1], [0, 1, 0]));

        Assert.Throws<ArgumentException>(() => GlbWriter.Write(model, new MemoryStream()));
    }

    [Fact]
    public void Morph_AddsEachWeightedDelta_AndRenormalisesOnlyMorphedNormals()
    {
        MeshPrimitive primitive = Triangle();
        var positions = new Vector3[3];
        var normals = new Vector3[3];

        ModelPose.Morph(primitive, [0.5f, 0], positions, normals);

        Assert.Equal([Vector3.Zero, Vector3.UnitX, new Vector3(0, 1, 1)], positions);
        Assert.Equal(Up, normals);

        ModelPose.Morph(primitive, [0.5f, 1], positions, normals);

        Assert.Equal([Vector3.Zero, new Vector3(1, 1, 0), new Vector3(0, 1, 1)], positions);
        Vector3 turned = Vector3.Normalize(new Vector3(1, 0, 1));
        foreach (Vector3 normal in normals)
            Assert.True(Vector3.Distance(turned, normal) < 1e-6f, $"expected {turned}, got {normal}");

        ModelPose.Morph(primitive, [], positions, normals);

        Assert.Equal(Corners, positions);
        Assert.Equal(Up, normals);
    }

    [Fact]
    public void Deform_FromMorphedSources_SkinsTheMorphedVertices()
    {
        var influence = new JointInfluences(0, 0, 0, 0, Vector4.UnitX);
        MeshPrimitive primitive = Triangle([influence, influence, influence]);
        var positions = new Vector3[3];
        var normals = new Vector3[3];
        ModelPose.Morph(primitive, [1, 0], positions, normals);

        ModelPose.Deform(primitive, positions, normals, [Matrix4x4.CreateTranslation(10, 0, 0)], positions, normals);

        Assert.Equal([new Vector3(10, 0, 0), new Vector3(11, 0, 0), new Vector3(10, 1, 2)], positions);
        Assert.Equal(Up, normals);
    }

    [Theory]
    [InlineData(-1f, 0f, 0f)]
    [InlineData(1f, 0.5f, 0.25f)]
    [InlineData(5f, 1f, 0.5f)]
    public void SampleWeights_ReplacesTheRestWeightsByTheClipsChannel(float time, float lift, float lean)
    {
        Model model = Morphing(Weights(AnimationInterpolation.Linear, [0, 2], [0, 0, 1, 0.5f]));
        var weights = new float[2];

        ModelPose.SampleWeights(model, model.Animations[0], time, 0, weights);

        Assert.Equal([lift, lean], weights);
    }

    [Fact]
    public void SampleWeights_WithoutAClip_GivesTheRestWeights_AndSampleLeavesTheTransformAlone()
    {
        Model model = Morphing(Weights(AnimationInterpolation.Step, [0, 2], [1, 1, 1, 1]));
        float[] weights = [9, 9];
        var local = new Matrix4x4[1];

        ModelPose.SampleWeights(model, null, 1, 0, weights);
        ModelPose.Sample(model, model.Animations[0], 1, local);

        Assert.Equal([0.25f, 0f], weights);
        Assert.Equal(Matrix4x4.Identity, local[0]);
    }

    [Fact]
    public void MorphWeights_SetByName_StartsFromRest_AndCountsItsChanges()
    {
        Model model = Morphing();
        ModelMorphWeights rest = ModelMorphWeights.FromRest(model);
        var morphs = new ModelMorphWeights();

        Assert.Equal([0.25f, 0f], rest[0]!);
        Assert.Null(morphs[0]);
        Assert.Equal(0, morphs.SetByName(model, "Frown", 1));
        Assert.Equal(0, morphs.Version);
        Assert.Equal(1, morphs.SetByName(model, "Lean", 1));
        Assert.Equal([0.25f, 1f], morphs[0]!);
        Assert.Equal(1, morphs.Version);
        morphs.Set(0, [0, 0.5f]);
        Assert.Equal([0f, 0.5f], morphs[0]!);
        Assert.Equal(2, morphs.Version);
    }

    [Fact]
    public void Pose_AppliesRestWeightsThenLiveOnes_AndComputesNothingWhenNothingChanged()
    {
        Model model = Morphing();
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(model);
        RenderScene scene = RenderScene.Of(prepared);
        Matrix4x4[] world = [Matrix4x4.CreateTranslation(0, 0, 1)];

        Assert.Equal(new Vector3(0, 1, 0.5f), scene.Positions.Span[2]);

        var morphs = new ModelMorphWeights();
        morphs.Set(0, [1, 1]);
        prepared.Pose(world, morphs);
        int version = scene.PoseVersion;

        Assert.Equal(new Vector3(1, 1, 1), scene.Positions.Span[1]);
        Assert.Equal(new Vector3(0, 1, 3), scene.Positions.Span[2]);
        Assert.True(Vector3.Distance(Vector3.Normalize(new Vector3(1, 0, 1)), scene.Normals.Span[0]) < 1e-6f);

        prepared.Pose(world, morphs);
        Assert.Equal(version, scene.PoseVersion);

        morphs.SetByName(model, "Lean", 0);
        prepared.Pose(world, morphs);
        Assert.Equal(version + 1, scene.PoseVersion);
        Assert.Equal(new Vector3(1, 0, 1), scene.Positions.Span[1]);

        prepared.Pose(world);
        Assert.Equal(new Vector3(0, 1, 1.5f), scene.Positions.Span[2]);
    }

    [Fact]
    public void Fbx_ReadsABlendShapeChannelAsANamedTargetOverItsControlPoints()
    {
        byte[] file = Scene(
            [
                Model(1, "Body"),
                Mesh(2, "Quad", QuadVertices, [0, 1, 2, ~3]),
                new FbxRecord("Deformer", 41L, "Shapes\0\u0001Deformer", "BlendShape"),
                new FbxRecord("Deformer", 42L, "SubDeformer::Smile\0\u0001SubDeformer", "BlendShapeChannel").With(
                    new FbxRecord("DeformPercent", 25.0)
                ),
                new FbxRecord("Geometry", 43L, "Smile\0\u0001Geometry", "Shape").With(
                    new FbxRecord("Indexes", new int[] { 2 }),
                    new FbxRecord("Vertices", new double[] { 0, 0, 1 }),
                    new FbxRecord("Normals", new double[] { 0, 0, 0 })
                ),
            ],
            [(1, 0, null), (2, 1, null), (41, 2, null), (42, 41, null), (43, 42, null)]
        );

        Model model = FbxReaderTests.Read(file);

        ModelMesh mesh = Assert.Single(model.Meshes);
        Assert.Equal(["Smile"], mesh.TargetNames);
        Assert.Equal([0.25f], mesh.Weights);
        MeshPrimitive primitive = Assert.Single(mesh.Primitives);
        MorphTarget target = Assert.Single(primitive.Targets);
        Assert.True(target.NormalDeltas.IsEmpty);
        Assert.Equal(primitive.Positions.Length, target.PositionDeltas.Length);
        for (int v = 0; v < primitive.Positions.Length; v++)
        {
            Vector3 expected = primitive.Positions.Span[v] == new Vector3(1, 1, 0) ? Vector3.UnitZ : Vector3.Zero;
            Assert.Equal(expected, target.PositionDeltas.Span[v]);
        }
    }
}
