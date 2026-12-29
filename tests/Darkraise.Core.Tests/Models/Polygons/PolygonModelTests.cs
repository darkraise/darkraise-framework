using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonModelTests
{
    private static readonly byte[] Red = [1, 2, 3];
    private static readonly byte[] Bumps = [4, 5];

    [Fact]
    public void SeveralMeshes_BecomeOneMesh_InMetres_ZUp()
    {
        Model model = Of(
            [
                new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateTranslation(0, 2, 0) },
                new ModelNode { Mesh = 1, LocalTransform = Matrix4x4.CreateRotationY(MathF.PI / 2) },
            ],
            Triangle(),
            Triangle()
        );

        PolygonMesh mesh = PolygonModel.Open(model, "two");

        Assert.Equal("two", mesh.Name);
        Assert.Equal([3, 3], mesh.Sizes.ToArray());
        // Y up (0, 2, 0) is Z up (0, 0, 2); a quarter turn about Y takes X to -Z, which is Y here.
        Near([new(0, 0, 2), new(1, 0, 2), new(0, 0, 3), new(0, 0, 0), new(0, 1, 0), new(0, 0, 1)], PlacesOf(mesh));
        Near([.. Enumerable.Repeat(-Vector3.UnitY, 3), .. Enumerable.Repeat(Vector3.UnitX, 3)], mesh.Normals.ToArray());
    }

    [Fact]
    public void AMirroredNode_KeepsItsFacesOutside()
    {
        Model model = Of([new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateScale(-2, 1, 1) }], Triangle());

        PolygonMesh mesh = PolygonModel.Open(model);

        Vector3[] at = PlacesOf(mesh);
        Vector3 face = Vector3.Normalize(Vector3.Cross(at[1] - at[0], at[2] - at[0]));
        Near([-Vector3.UnitY], [face]);
        Near([-Vector3.UnitY, -Vector3.UnitY, -Vector3.UnitY], mesh.Normals.ToArray());
        Assert.Equal(-2, at.Min(p => p.X));
    }

    [Fact]
    public void VerticesOnOnePlace_BecomeOnePoint_AndKeepTheirOwnUvs()
    {
        // A square whose two triangles share no vertex, as a seam leaves it.
        var square = new MeshPrimitive
        {
            Positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 0, 0), new(1, 1, 0), new(0, 1, 0) },
            TexCoords = [new Vector2[] { new(0, 1), new(.5f, 1), new(.5f, 0), new(.6f, 1), new(1, .25f), new(.6f, 0) }],
            Indices = new uint[] { 0, 1, 2, 3, 4, 5 },
        };

        PolygonMesh mesh = PolygonModel.Open(Of([new ModelNode { Mesh = 0 }], square));

        Assert.Equal(4, mesh.Points.Length);
        Assert.Equal(new Vector2(0, 0), mesh.Uvs[0].Values.Span[0]);
        Assert.Equal(new Vector2(1, .75f), mesh.Uvs[0].Values.Span[4]);
        Assert.Equal(1, PolygonMeasures.Of(mesh).Edges - 4);
    }

    [Fact]
    public void AModelWithoutUvsAndNormals_HasNone()
    {
        var bare = new MeshPrimitive { Positions = Triangle().Positions, Indices = Triangle().Indices };

        PolygonMesh mesh = PolygonModel.Open(Of([new ModelNode { Mesh = 0 }], bare));

        Assert.Empty(mesh.Uvs);
        Assert.Equal(0, mesh.Normals.Length);
        Assert.Equal("material", mesh.Materials[0].Name);
    }

    [Fact]
    public void WhereOneMeshHasNoNormals_ItsFacesGiveThem()
    {
        var bare = new MeshPrimitive { Positions = Triangle().Positions, Indices = Triangle().Indices };
        MeshPrimitive other = Triangle(normal: Vector3.UnitX);

        PolygonMesh mesh = PolygonModel.Open(Of([new ModelNode { Mesh = 0 }, new ModelNode { Mesh = 1 }], bare, other));

        Near([.. Enumerable.Repeat(-Vector3.UnitY, 3), .. Enumerable.Repeat(Vector3.UnitX, 3)], mesh.Normals.ToArray());
    }

    [Fact]
    public void MaterialsComeAlong_WithTheirPictures_AndNamesOfTheirOwn()
    {
        var model = new Model
        {
            Nodes = [new ModelNode { Mesh = 0 }],
            SceneRoots = [0],
            Meshes = [new ModelMesh { Primitives = [Triangle(material: 2), Triangle(material: 1)] }],
            Images = [new ModelImage { Data = Red }, new ModelImage { Data = Bumps }],
            Textures = [new ModelTexture(0, TextureSampler.Default), new ModelTexture(1, TextureSampler.Default)],
            Materials =
            [
                new ModelMaterial { Name = "unused" },
                new ModelMaterial { Name = "wood" },
                new ModelMaterial
                {
                    Name = "wood",
                    BaseColorFactor = new Vector4(.5f, .25f, 1, .5f),
                    BaseColorTexture = new TextureSlot(0, 0),
                    NormalTexture = new TextureSlot(1, 0),
                    NormalScale = .5f,
                },
            ],
        };

        PolygonMesh mesh = PolygonModel.Open(model);

        Assert.Equal(["wood", "wood.1"], mesh.Materials.Select(m => m.Name));
        Assert.Equal([0, 1], mesh.FaceMaterials.ToArray());
        Assert.Equal(new Vector3(.5f, .25f, 1), mesh.Materials[0].Colour);
        Assert.Equal(Red, mesh.Materials[0].ColourPicture!.Data.ToArray());
        Assert.Equal(Bumps, mesh.Materials[0].NormalPicture!.Data.ToArray());
        Assert.Equal(.5f, mesh.Materials[0].NormalPicture!.Strength);
        Assert.Null(mesh.Materials[1].ColourPicture);

        Model again = mesh.ToModel();
        ModelMaterial wood = again.Materials[0];
        Assert.Equal(Red, again.Images[again.Textures[wood.BaseColorTexture!.Value.Texture].Image!.Value].Data.ToArray());
        Assert.Equal(Bumps, again.Images[again.Textures[wood.NormalTexture!.Value.Texture].Image!.Value].Data.ToArray());
        Assert.Equal(.5f, wood.NormalScale);
        // V runs down in a model and up here; there and back it is the same.
        Assert.Equal(new Vector2(0, 1), again.Meshes[0].Primitives[0].TexCoords[0].Span[0]);
    }

    [Theory]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(float.NaN)]
    public void AStrengthThatIsNoNumber_CanStillBeWritten(float strength)
    {
        var model = new Model
        {
            Nodes = [new ModelNode { Mesh = 0 }],
            SceneRoots = [0],
            Meshes = [new ModelMesh { Primitives = [Triangle(material: 0)] }],
            Images = [new ModelImage { Data = Bumps }],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Materials = [new ModelMaterial { NormalTexture = new TextureSlot(0, 0), NormalScale = strength }],
        };

        PolygonMesh mesh = PolygonModel.Open(model);

        Assert.True(float.IsFinite(mesh.Materials[0].NormalPicture!.Strength));
        Darkraise.Models.Gltf.GlbWriter.Write(mesh.ToModel(), Stream.Null);
    }

    [Fact]
    public void AFaceThatHasAPlaceTwice_IsLeftOut_AndOneAtLeastIsNeeded()
    {
        MeshPrimitive good = Triangle();
        var thin = new MeshPrimitive { Positions = good.Positions, Indices = new uint[] { 0, 1, 1, 0, 1, 2 } };
        var none = new MeshPrimitive { Positions = good.Positions, Indices = new uint[] { 0, 1, 1 } };

        Assert.Equal(1, PolygonModel.Open(Of([new ModelNode { Mesh = 0 }], thin)).TriangleCount);
        Assert.Throws<MalformedFileException>(() => PolygonModel.Open(Of([new ModelNode { Mesh = 0 }], none)));
        Assert.Throws<MalformedFileException>(() => PolygonModel.Open(new Model()));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(2e6f)]
    public void AVertexThatIsNowhere_IsRefused(float x)
    {
        var lost = new MeshPrimitive
        {
            Positions = new Vector3[] { new(x, 0, 0), new(1, 0, 0), new(0, 1, 0) },
            Indices = new uint[] { 0, 1, 2 },
        };

        Assert.Throws<MalformedFileException>(() => PolygonModel.Open(Of([new ModelNode { Mesh = 0 }], lost)));
    }

    [Fact]
    public void AVertexThatNoFaceShows_IsNoPartOfTheMesh()
    {
        var part = new MeshPrimitive
        {
            Positions = new Vector3[] { new(float.NaN, 0, 0), new(0, 0, 0), new(1, 0, 0), new(5, 5, 5), new(0, 1, 0) },
            Indices = new uint[] { 1, 2, 4, 1, 1, 3 },
        };

        PolygonMesh mesh = PolygonModel.Open(Of([new ModelNode { Mesh = 0 }], part));

        Assert.Equal(3, mesh.Points.Length);
        Assert.Equal([0, 1, 2], mesh.Corners.ToArray());
    }

    [Fact]
    public void ManyNodesOnOneLongList_CostWhatTheyShow()
    {
        // 400 nodes each draw one triangle out of 200,000 vertices: placed whole each time, that is a gigabyte.
        Vector3[] places = new Vector3[200_000];
        (places[^2], places[^1]) = (Vector3.UnitX, Vector3.UnitY);
        var part = new MeshPrimitive { Positions = places, Indices = new uint[] { 0, 199_998, 199_999 } };
        ModelNode[] nodes =
        [
            .. Enumerable
                .Range(0, 400)
                .Select(i => new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateTranslation(0, 0, i) }),
        ];
        Model model = Of(nodes, part);
        long before = GC.GetAllocatedBytesForCurrentThread();

        PolygonMesh mesh = PolygonModel.Open(model);

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 32 * 1024 * 1024);
        Assert.Equal(1_200, mesh.Points.Length);
    }

    [Fact]
    public void ASkin_PlacesItsMesh_AndIsReckonedOnceForAllNodesOnIt()
    {
        // 1,000 joints for each of 1,000 nodes would be 64 MB. The last joint moves by one and turns Y to Z.
        const int Count = 1_000;
        var part = new MeshPrimitive
        {
            Positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) },
            Normals = Enumerable.Repeat(Vector3.UnitZ, 3).ToArray(),
            Indices = new uint[] { 0, 1, 2 },
            Influences = Enumerable.Repeat(new JointInfluences(Count - 1, 0, 0, 0, new Vector4(1, 0, 0, 0)), 3).ToArray(),
        };
        Matrix4x4 moved = Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 0, 1);
        ModelNode[] nodes =
        [
            .. Enumerable
                .Range(0, Count)
                .Select(i => new ModelNode { LocalTransform = i == Count - 1 ? moved : Matrix4x4.Identity }),
            .. Enumerable
                .Range(0, Count)
                .Select(i => new ModelNode
                {
                    Mesh = 0,
                    Skin = 0,
                    LocalTransform = Matrix4x4.CreateScale(-1 - i, 1, 1),
                }),
        ];
        var model = new Model
        {
            Nodes = nodes,
            SceneRoots = [.. Enumerable.Range(0, nodes.Length)],
            Meshes = [new ModelMesh { Primitives = [part] }],
            Skins =
            [
                new ModelSkin
                {
                    Joints = [.. Enumerable.Range(0, Count)],
                    InverseBindMatrices = [.. Enumerable.Repeat(Matrix4x4.Identity, Count)],
                },
            ],
        };
        long before = GC.GetAllocatedBytesForCurrentThread();

        PolygonMesh mesh = PolygonModel.Open(model, limits: new PolygonLimits { MaxBones = Count });

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 16 * 1024 * 1024);
        Assert.Equal(Count, mesh.TriangleCount);
        // The joints place it, not the node: Y up (x, y, z) is (x, -z, y) here.
        Near([new(0, -1, 0), new(1, -1, 0), new(0, -2, 0)], PlacesOf(mesh)[..3]);
        Near([-Vector3.UnitZ], mesh.Normals.ToArray()[..1]);
    }

    [Fact]
    public void MaterialsThatShareAPicture_ShareOneImage()
    {
        var picture = new PolygonPicture(Red, TextureSampler.Default);
        PolygonMesh square = Polygons.With(Polygons.Grid(2, 1), new Vector2[8]);
        var mesh = new PolygonMesh
        {
            Name = "two",
            Points = square.Points,
            Sizes = square.Sizes,
            Corners = square.Corners,
            Uvs = square.Uvs,
            FaceMaterials = new[] { 0, 1 },
            Materials =
            [
                new PolygonMaterial("a", Vector3.One) { ColourPicture = picture },
                new PolygonMaterial("b", Vector3.UnitX) { ColourPicture = picture with { Layer = 0 } },
            ],
        };

        Model model = mesh.ToModel();

        Assert.Equal(Red, Assert.Single(model.Images).Data.ToArray());
        Assert.All(model.Materials, m => Assert.Equal(0, model.Textures[m.BaseColorTexture!.Value.Texture].Image));
    }

    [Fact]
    public void MoreThanAllowed_IsRefused_AndAStopIsHeard()
    {
        Model model = Of([new ModelNode { Mesh = 0 }, new ModelNode { Mesh = 0 }], Triangle());

        Assert.Throws<ModelLimitExceededException>(() => PolygonModel.Open(model, limits: new PolygonLimits { MaxPoints = 5 }));
        Assert.Throws<ModelLimitExceededException>(() => PolygonModel.Open(model, limits: new PolygonLimits { MaxUvLayers = 0 }));
        Assert.Throws<OperationCanceledException>(() =>
            PolygonModel.Open(model, cancellationToken: new CancellationToken(canceled: true))
        );
    }

    private static MeshPrimitive Triangle(Vector3? normal = null, int? material = null) =>
        new()
        {
            Positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) },
            Normals = Enumerable.Repeat(normal ?? Vector3.UnitZ, 3).ToArray(),
            TexCoords = [new Vector2[] { new(0, 1), new(1, 1), new(0, 0) }],
            Indices = new uint[] { 0, 1, 2 },
            Material = material,
        };

    private static Model Of(ModelNode[] nodes, params MeshPrimitive[] meshes) =>
        new()
        {
            Nodes = nodes,
            SceneRoots = [.. Enumerable.Range(0, nodes.Length)],
            Meshes = [.. meshes.Select(primitive => new ModelMesh { Primitives = [primitive] })],
        };

    private static Vector3[] PlacesOf(PolygonMesh mesh) => [.. mesh.Corners.ToArray().Select(point => mesh.Points.Span[point])];

    private static void Near(Vector3[] expected, Vector3[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(Vector3.Distance(expected[i], actual[i]) < 1e-5f, $"{i}: {expected[i]} expected, {actual[i]} is there");
    }
}
