using System.Numerics;
using Darkraise.Models;

namespace Darkraise.Tests.Models;

public sealed class ModelFactsTests
{
    [Fact]
    public void Of_CountsTheSceneAsDrawn_AMeshUsedTwiceCountingTwice()
    {
        var model = new Model
        {
            Meshes = [new ModelMesh { Primitives = [Quad(), Triangle()] }, new ModelMesh { Primitives = [Triangle()] }],
            Nodes =
            [
                new ModelNode { Mesh = 0, Children = [1, 2] },
                new ModelNode { Parent = 0, Mesh = 0 },
                new ModelNode { Parent = 0 },
                new ModelNode { Mesh = 1 },
            ],
            SceneRoots = [0],
            Materials = [new ModelMaterial(), new ModelMaterial(), new ModelMaterial()],
            Textures = [new ModelTexture(0, TextureSampler.Default), new ModelTexture(null, TextureSampler.Default)],
        };

        ModelFacts facts = ModelFacts.Of(model);

        Assert.Equal(2 * (4 + 3), facts.Vertices);
        Assert.Equal(2 * (2 + 1), facts.Triangles);
        Assert.Equal(3, facts.Materials);
        Assert.Equal(2, facts.Textures);
    }

    [Fact]
    public void Of_WithoutSceneRoots_DrawsEveryRootNode()
    {
        var model = new Model
        {
            Meshes = [new ModelMesh { Primitives = [Triangle()] }],
            Nodes = [new ModelNode { Mesh = 0 }, new ModelNode { Mesh = 0 }],
        };

        Assert.Equal(2, ModelFacts.Of(model).Triangles);
    }

    [Fact]
    public void Of_GivesTheWorldBoxOfTheDrawnScene()
    {
        var model = new Model
        {
            Meshes = [new ModelMesh { Primitives = [Quad()] }],
            Nodes =
            [
                new ModelNode { Children = [1], LocalTransform = Matrix4x4.CreateScale(2) },
                new ModelNode
                {
                    Parent = 0,
                    Mesh = 0,
                    LocalTransform = Matrix4x4.CreateTranslation(1, 0, 0),
                },
            ],
        };

        ModelFacts facts = ModelFacts.Of(model);

        Assert.Equal(new Vector3(2, 0, 0), facts.Bounds.Min);
        Assert.Equal(new Vector3(4, 2, 0), facts.Bounds.Max);
    }

    [Fact]
    public void Of_AnEmptyModel_HasNothingAndAnEmptyBox()
    {
        ModelFacts facts = ModelFacts.Of(new Model());

        Assert.Equal((0L, 0L), (facts.Vertices, facts.Triangles));
        Assert.True(facts.Bounds.IsEmpty);
    }

    [Fact]
    public void Bones_AreTheDistinctJointNodesOfEverySkin()
    {
        var model = new Model
        {
            Nodes = [new ModelNode(), new ModelNode(), new ModelNode(), new ModelNode()],
            Skins = [new ModelSkin { Joints = [0, 1, 2] }, new ModelSkin { Joints = [2, 3] }],
        };

        Assert.Equal(4, ModelFacts.Of(model).Bones);
        Assert.Equal(0, ModelFacts.Of(new Model()).Bones);
    }

    private static MeshPrimitive Quad() =>
        new()
        {
            Positions = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0) },
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
        };

    private static MeshPrimitive Triangle() =>
        new() { Positions = new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }, Indices = new uint[] { 0, 1, 2 } };
}
