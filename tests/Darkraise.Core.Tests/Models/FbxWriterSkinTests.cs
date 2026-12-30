using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models;

/// <summary>A mesh with bones, written as FBX and read again.</summary>
public sealed class FbxWriterSkinTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryBonePlaceTurnAndWeight_IsReadAsItWas(int seed)
    {
        PolygonMesh mesh = Doll(seed);

        Model model = FbxReaderTests.Read(Write(mesh));
        PolygonMesh read = PolygonModel.Open(model, options: new PolygonModelOptions { Apart = true });

        Assert.Empty(model.Report.Notes);
        PolygonSkin expected = mesh.Skin!;
        PolygonSkin skin = read.Skin!;
        Assert.Equal(expected.Bones.Count, skin.Bones.Count);
        foreach (PolygonBone bone in expected.Bones)
        {
            PolygonBone same = skin.Bones.Single(other => other.Name == bone.Name);
            Assert.Equal(NameOf(expected, bone.Parent), NameOf(skin, same.Parent));
            AssertNear(bone.Place, same.Place);
            Assert.True(Apart(bone.Turn, same.Turn) < 2e-6f, $"{bone} became {same}");
        }

        Dictionary<Vector3, int> pointAt = Enumerable
            .Range(0, mesh.Points.Length)
            .ToDictionary(i => Rounded(mesh.Points.Span[i]));
        for (int i = 0; i < read.Points.Length; i++)
        {
            int point = pointAt[Rounded(read.Points.Span[i])];
            AssertNear(mesh.Points.Span[point], read.Points.Span[i]);
            for (int bone = 0; bone < expected.Bones.Count; bone++)
            {
                int same = skin.Bones.Index().Single(other => other.Item.Name == expected.Bones[bone].Name).Index;
                Assert.Equal(WeightOf(expected.Weights.Span[point], bone), WeightOf(skin.Weights.Span[i], same), 1e-6f);
            }
        }

        Assert.All(read.Normals.ToArray(), normal => Assert.Equal(1, normal.Length(), 1e-5f));
        AssertNear(mesh.Normals.Span[0], read.Normals.Span[0]);

        static float Apart(Quaternion a, Quaternion b) => MathF.Min((a - b).Length(), (a + b).Length());
        static string? NameOf(PolygonSkin skin, int bone) => bone < 0 ? null : skin.Bones[bone].Name;
        static Vector3 Rounded(Vector3 v) => new(MathF.Round(v.X, 3), MathF.Round(v.Y, 3), MathF.Round(v.Z, 3));
    }

    [Fact]
    public void ABoneUnderAScaledOne_StandsWhereTheModelHadIt()
    {
        // The second node is twice as large and thinner in one direction, so what hangs on it is farther out.
        var above = new NodeTransform(Vector3.UnitY, Quaternion.CreateFromYawPitchRoll(.3f, .2f, .1f), new Vector3(2, 2, .5f));
        var end = new NodeTransform(new Vector3(.1f, .4f, .2f), Quaternion.CreateFromYawPitchRoll(.5f, 0, 1), Vector3.One);
        Matrix4x4 aboveWorld = above.ToMatrix();
        Matrix4x4 endWorld = end.ToMatrix() * aboveWorld;
        Assert.True(Matrix4x4.Invert(aboveWorld, out Matrix4x4 aboveBack) & Matrix4x4.Invert(endWorld, out Matrix4x4 endBack));
        var model = new Model
        {
            Nodes =
            [
                new ModelNode
                {
                    Name = "above",
                    Children = [1],
                    LocalTransform = aboveWorld,
                },
                new ModelNode
                {
                    Name = "end",
                    Parent = 0,
                    LocalTransform = end.ToMatrix(),
                },
                new ModelNode
                {
                    Name = "body",
                    Mesh = 0,
                    Skin = 0,
                },
            ],
            SceneRoots = [0, 2],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) },
                            Indices = new uint[] { 0, 1, 2 },
                            Influences = new[] { Whole(0), Whole(1), Whole(1) },
                        },
                    ],
                },
            ],
            Skins = [new ModelSkin { Joints = [0, 1], InverseBindMatrices = [aboveBack, endBack] }],
        };

        Model read = FbxReaderTests.Read(Write(PolygonModel.Open(model)));

        int bone = read.Nodes.Index().Single(node => node.Item.Name == "end").Index;
        AssertNear(endWorld.Translation, read.WorldTransform(bone).Translation);
        AssertNear(
            Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, endWorld)),
            Vector3.TransformNormal(Vector3.UnitY, read.WorldTransform(bone))
        );
    }

    [Fact]
    public void TheFile_HoldsWhatModellingProgramsWrite_AndTheSameBytesTwice()
    {
        PolygonMesh mesh = Doll(1);
        byte[] file = Write(mesh);

        Assert.Equal(file, Write(mesh));
        FbxNode[] roots = Roots(file);
        FbxNode[] objects = [.. roots.Single(node => node.Name == "Objects").Children];
        FbxNode definitions = roots.Single(node => node.Name == "Definitions");
        foreach (FbxNode kind in definitions.ChildrenNamed("ObjectType").Where(kind => kind.Text(0) != "GlobalSettings"))
            Assert.Equal(
                (kind.Text(0), objects.Count(node => node.Name == kind.Text(0))),
                (kind.Text(0), (int)kind.Child("Count")!.Long(0))
            );
        // Every bone has its points, also the one that has none, and stands in the bind pose with the two nodes above.
        Assert.Equal(mesh.Skin!.Bones.Count, objects.Count(node => node.Name == "Deformer" && node.Text(2) == "Cluster"));
        FbxNode pose = objects.Single(node => node.Name == "Pose");
        Assert.Equal(mesh.Skin.Bones.Count + 2, pose.ChildrenNamed("PoseNode").Count());
        long[] ids = [.. objects.Select(node => node.Long(0))];
        Assert.Equal(ids.Length, ids.Distinct().Count());

        FbxNode[] plain = Roots(Write(Bare(mesh)));
        Assert.DoesNotContain(plain.Single(node => node.Name == "Objects").Children, node => node.Name is "Pose" or "Deformer");
    }

    [Fact]
    public void AnEmptyNodeBesideBones_StandsWhereItDoesWithoutThem()
    {
        PolygonNode socket = new("socket", new Vector3(1, 2, 3), Quaternion.CreateFromYawPitchRoll(.3f, .5f, .7f), 2);
        PolygonMesh mesh = Doll(1).With(nodes: [socket]);

        Matrix4x4 with = Of(FbxReaderTests.Read(Write(mesh)));
        Matrix4x4 without = Of(FbxReaderTests.Read(Write(Bare(mesh))));

        foreach (Vector3 at in new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            AssertNear(Vector3.Transform(at, without), Vector3.Transform(at, with));

        static Matrix4x4 Of(Model model) =>
            model.WorldTransform(model.Nodes.Index().Single(node => node.Item.Name == "socket").Index);
    }

    [Fact]
    public void ABoneWithoutATurn_IsRefused()
    {
        PolygonMesh mesh = Doll(1);
        var bone = new PolygonBone("still", -1, default, default);
        var skin = new PolygonSkin { Bones = [bone], Weights = new JointInfluences[mesh.Points.Length] };

        Assert.Throws<ArgumentException>(() => Write(mesh.With(skin: skin)));
    }

    /// <summary>A sheet on nine bones that hang on each other anyhow, one of them without a point, and some points without a bone.</summary>
    private static PolygonMesh Doll(int seed)
    {
        var dice = new Random(seed);
        PolygonMesh sheet = Grid(6, 6, (x, y) => (x * y % 5) + 1);
        PolygonBone[] bones =
        [
            .. Enumerable
                .Range(0, 9)
                .Select(i => new PolygonBone(
                    $"bone {i}",
                    i == 0 ? -1 : dice.Next(i),
                    new Vector3(Next(), Next(), Next()),
                    Quaternion.Normalize(new Quaternion(Next(), Next(), Next(), Next()))
                )),
        ];
        // One turned a quarter about each axis, where angles are hard to tell.
        bones[4] = bones[4] with
        {
            Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2),
        };
        var mix = new SkinMix();
        JointInfluences[] weights =
        [
            .. Enumerable
                .Range(0, sheet.Points.Length)
                .Select(i =>
                {
                    for (int n = 0; n < i % 6; n++)
                        mix.Add((ushort)dice.Next(8), dice.NextDouble() + .01);
                    return mix.Take();
                }),
        ];
        return sheet.With(
            normals: Enumerable.Repeat(Vector3.Normalize(new Vector3(1, 2, 3)), sheet.Corners.Length).ToArray(),
            skin: new PolygonSkin { Bones = bones, Weights = weights }
        );

        float Next() => (float)((dice.NextDouble() * 2) - 1);
    }

    /// <summary>The mesh without its bones.</summary>
    private static PolygonMesh Bare(PolygonMesh mesh) =>
        new()
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Materials = mesh.Materials,
            Nodes = mesh.Nodes,
        };

    private static JointInfluences Whole(ushort bone) => new(bone, 0, 0, 0, new Vector4(1, 0, 0, 0));

    private static float WeightOf(JointInfluences at, int bone) =>
        (at.Joint0 == bone ? at.Weights.X : 0)
        + (at.Joint1 == bone ? at.Weights.Y : 0)
        + (at.Joint2 == bone ? at.Weights.Z : 0)
        + (at.Joint3 == bone ? at.Weights.W : 0);

    private static FbxNode[] Roots(byte[] file) =>
        FbxParser.Parse(file, new ModelBudget(ModelLimits.Default), CancellationToken.None).Roots;

    private static byte[] Write(PolygonMesh mesh)
    {
        using var output = new MemoryStream();
        FbxWriter.Write(mesh, output);
        return output.ToArray();
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} expected, {actual} is there");
}
