using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models;

public sealed class FbxWriterTests
{
    [Fact]
    public void WhatIsWritten_IsReadAgain_WithYUpAndInMetres()
    {
        PolygonMesh leaf = Read(Leaf).Mesh;

        Model model = Reread(leaf);

        Assert.Empty(model.Report.Notes);
        MeshPrimitive read = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Assert.Equal([new(0, 0, 0), new(1, 0, 0), new(1, 0, -1), new(0, 0.5f, -1)], read.Positions.ToArray());
        Assert.Equal(Enumerable.Repeat(Vector3.UnitY, 4), read.Normals.ToArray());
        Assert.Equal([new(0, 1), new(1, 1), new(1, 0), new(0, 0)], Assert.Single(read.TexCoords).ToArray());
        ModelMaterial material = Assert.Single(model.Materials);
        Assert.Equal("green", material.Name);
        Vector4 colour = material.BaseColorFactor;
        AssertNear(new Vector3(0.2f, 0.5f, 0.1f), new(colour.X, colour.Y, colour.Z));
    }

    [Fact]
    public void Faces_KeepTheirCornersAndTheirOrder()
    {
        PolygonMesh mesh = Of(
            [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(0.5f, 2, 0), new(2, 0, 1)],
            [1, 5, 2],
            [0, 1, 2, 4, 3],
            [3, 2, 1, 0]
        );

        FbxNode geometry = Geometry(Write(mesh));

        Assert.Equal([1, 5, ~2, 0, 1, 2, 4, ~3, 3, 2, 1, ~0], geometry.ChildInts("PolygonVertexIndex")!);
        Assert.Equal([0, 0, 0, 1, 0, 0, 1, 0, -1, 0, 0, -1, 0.5, 0, -2, 2, 1, 0], geometry.ChildDoubles("Vertices")!);
    }

    [Fact]
    public void Layers_KeepNamesOrderAndValues_ColoursAsTheyAre()
    {
        PolygonMesh leaf = Read(Leaf).Mesh;
        PolygonMesh two = new()
        {
            Name = leaf.Name,
            Points = leaf.Points,
            Sizes = leaf.Sizes,
            Corners = leaf.Corners,
            Materials = leaf.Materials,
            Colours = leaf.Colours,
            Uvs = [.. leaf.Uvs, new("Wind", new Vector2[] { new(0.5f, 7), new(0.5f, 7), new(-1, 7), new(0.5f, 7) })],
        };

        FbxNode geometry = Geometry(Write(two));

        FbxNode[] uvs = [.. geometry.ChildrenNamed("LayerElementUV")];
        Assert.Equal(["UVMap", "Wind"], uvs.Select(layer => layer.ChildText("Name")));
        Assert.Equal([0L, 1L], uvs.Select(layer => layer.Long(0)));
        // A value stands there once, and each corner says which it has.
        Assert.Equal([0.5, 7, -1, 7], uvs[1].ChildDoubles("UV")!);
        Assert.Equal([0, 0, 1, 0], uvs[1].ChildInts("UVIndex")!);
        FbxNode colours = Assert.Single(geometry.ChildrenNamed("LayerElementColor"));
        Assert.Equal("Col", colours.ChildText("Name"));
        Assert.Equal(
            leaf.Colours[0].Values.ToArray().SelectMany(v => new double[] { v.X, v.Y, v.Z, v.W }),
            colours.ChildDoubles("Colors")!
        );
        Assert.Equal(
            [
                "0 LayerElementNormal 0",
                "0 LayerElementSmoothing 0",
                "0 LayerElementColor 0",
                "0 LayerElementUV 0",
                "0 LayerElementMaterial 0",
                "1 LayerElementUV 1",
            ],
            geometry
                .ChildrenNamed("Layer")
                .SelectMany(layer =>
                    layer
                        .ChildrenNamed("LayerElement")
                        .Select(e => $"{layer.Long(0)} {e.ChildText("Type")} {e.Child("TypedIndex")!.Long(0)}")
                )
        );
    }

    [Fact]
    public void Materials_KeepNamesWithDots_TheirOrder_AndTheirFaces()
    {
        PolygonMesh mesh = new()
        {
            Name = "crate.with.dots",
            Points = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0) },
            Sizes = new[] { 3, 3 },
            Corners = new[] { 0, 1, 2, 0, 2, 3 },
            Materials = [new("a.lid", Vector3.One), new("unused", Vector3.One), new("a.side", Vector3.Zero)],
            FaceMaterials = new[] { 2, 0 },
        };

        Model model = Reread(mesh);

        Assert.Equal("crate.with.dots", Assert.Single(model.Nodes).Name);
        Assert.Equal(["a.lid", "unused", "a.side"], model.Materials.Select(material => material.Name));
        Assert.All(model.Materials, material => Assert.InRange(material.RoughnessFactor, 0.4999f, 0.5001f));
        Assert.Equal([2, 0], Geometry(Write(mesh)).Child("LayerElementMaterial")!.ChildInts("Materials")!);
        MeshPrimitive[] parts = [.. Assert.Single(model.Meshes).Primitives];
        Assert.Equal(["a.lid", "a.side"], parts.Select(part => model.Materials[part.Material!.Value].Name));
        Assert.Contains(new Vector3(0, 0, -1), parts[0].Positions.ToArray());
    }

    [Theory]
    [InlineData(0, 0, 0, 1)]
    [InlineData(0, 0, 0.6f, 0.8f)]
    [InlineData(0.1f, -0.7f, 0.3f, 0.2f)]
    [InlineData(-0.5f, 0.5f, 0.5f, 0.5f)]
    // Turned a quarter about the file's Y, where two of the three angles are one.
    [InlineData(0, 0, 0.70710678f, 0.70710678f)]
    [InlineData(0.5f, 0.5f, 0.5f, 0.5f)]
    [InlineData(0.27f, 0.65328f, -0.65328f, 0.27f)]
    public void AnEmptyNode_KeepsPlaceTurnAndScale(float x, float y, float z, float w)
    {
        var turn = Quaternion.Normalize(new Quaternion(x, y, z, w));
        PolygonMesh mesh = new()
        {
            Name = "stem",
            Points = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(1, 1, 0) },
            Sizes = new[] { 3 },
            Corners = new[] { 0, 1, 2 },
            Materials = [new("a", Vector3.One)],
            Nodes = [new("socket.leaf.01", new(1, 2, 3), turn, 0.25f), new("other", default, Quaternion.Identity, 1)],
        };

        Model model = Reread(mesh);

        Assert.Equal(["stem", "socket.leaf.01", "other"], model.Nodes.Select(node => node.Name));
        Assert.Equal([1, 2], model.Nodes[0].Children);
        ModelNode node = model.Nodes[1];
        Assert.Null(node.Mesh);
        // A place on the node, turned and grown as the node says with Z up, and then with Y up.
        foreach (Vector3 at in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        {
            Vector3 there = new Vector3(1, 2, 3) + (Vector3.Transform(at, turn) * 0.25f);
            AssertNear(YUp(there), Vector3.Transform(YUp(at), node.LocalTransform));
        }

        static Vector3 YUp(Vector3 v) => new(v.X, v.Z, -v.Y);
    }

    [Fact]
    public void AMeshWithoutColoursAndUvsAndNormals_GetsItsOwnNormals()
    {
        PolygonMesh cube = Cube();

        MeshPrimitive read = Assert.Single(Assert.Single(Reread(cube).Meshes).Primitives);

        Assert.Empty(read.TexCoords);
        Assert.Equal(0, read.Colors.Length);
        Assert.Equal(36, read.Indices.Length);
        Assert.All(
            read.Positions.ToArray().Zip(read.Normals.ToArray()),
            corner => AssertNear(Vector3.Normalize(corner.First), corner.Second)
        );
    }

    [Fact]
    public void TheSameMesh_GivesTheSameBytes_WhereverTheyGo()
    {
        PolygonMesh leaf = Read(Leaf).Mesh;
        using var behind = new MemoryStream();
        behind.Write([1, 2, 3]);

        FbxWriter.Write(leaf, behind);

        byte[] alone = Write(leaf);
        Assert.Equal(alone, Write(leaf));
        Assert.Equal(alone, behind.ToArray()[3..]);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("abcdefghijk")]
    [InlineData("abcdefghijklmno")]
    public void TheFoot_StandsAtAMultipleOf16(string name)
    {
        byte[] file = Write(Read(Triangle + $", \"name\": \"{name}\"").Mesh);

        Assert.Equal(7400, BitConverter.ToInt32(file, file.Length - 140));
        Assert.Equal(0, (file.Length - 140) % 16);
        Assert.Equal(0, file[^141]);
    }

    [Fact]
    public void WhatNoFileCanHold_IsRefused_AndNothingIsWritten()
    {
        PolygonMesh cube = Cube();
        Vector3[] points = [.. cube.Points.ToArray()];
        points[3].Y = float.NaN;
        using var output = new MemoryStream();

        Refused("point", With(points: points));
        Refused("no turn", With(nodes: [new("a", default, default, 1)]));
        Refused("holds a zero", With(nodes: [new("a\0b", default, Quaternion.Identity, 1)]));
        Refused("Corners", With(sizes: [4]));
        Assert.Equal(0, output.Length);

        void Refused(string why, PolygonMesh mesh) =>
            Assert.Contains(why, Assert.ThrowsAny<ArgumentException>(() => FbxWriter.Write(mesh, output)).Message);

        PolygonMesh With(Vector3[]? points = null, int[]? sizes = null, PolygonNode[]? nodes = null) =>
            new()
            {
                Name = "cube",
                Points = points ?? cube.Points,
                Sizes = sizes ?? cube.Sizes,
                Corners = cube.Corners,
                Materials = cube.Materials,
                Nodes = nodes ?? [],
            };
    }

    [Fact]
    public void AStop_IsHeard_BeforeAnythingIsWritten()
    {
        using var output = new MemoryStream();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            FbxWriter.Write(Cube(), output, new CancellationToken(canceled: true))
        );
        Assert.Equal(0, output.Length);
    }

    private static byte[] Write(PolygonMesh mesh)
    {
        using var stream = new MemoryStream();
        FbxWriter.Write(mesh, stream);
        return stream.ToArray();
    }

    private static Model Reread(PolygonMesh mesh) => FbxReaderTests.Read(Write(mesh));

    private static FbxNode Geometry(byte[] file)
    {
        FbxNode[] records = [.. FbxParser.Parse(file, new ModelBudget(ModelLimits.Default), CancellationToken.None).Roots];
        return records.Single(record => record.Name == "Objects").Child("Geometry")!;
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"expected {expected}, is {actual}");
}
