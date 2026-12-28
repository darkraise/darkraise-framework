using System.Numerics;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using static Darkraise.Tests.Models.FbxRecord;
using static Darkraise.Tests.Models.FbxTestFiles;

namespace Darkraise.Tests.Models;

public sealed class FbxReaderTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    // The quad as one polygon; normals per corner, texture coordinates by index.
    private static FbxRecord QuadMesh(long id = 2) =>
        Mesh(
            id,
            "Quad",
            QuadVertices,
            [0, 1, 2, ~3],
            Layer(
                "LayerElementNormal",
                "ByPolygonVertex",
                "Direct",
                "Normals",
                new double[] { 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 }
            ),
            Layer(
                "LayerElementUV",
                "ByPolygonVertex",
                "IndexToDirect",
                "UV",
                new double[] { 0, 0, 1, 0, 1, 1, 0, 1 },
                "UVIndex",
                [0, 1, 2, 3]
            )
        );

    [Fact]
    public void CanRead_TheBinarySignature_OrTheFbxExtension()
    {
        var reader = new FbxReader();
        byte[] header = Write([]).AsSpan(0, 16).ToArray();

        Assert.True(reader.CanRead(header, null));
        Assert.True(reader.CanRead("; FBX 7.4.0"u8, ".FBX"));
        Assert.False(reader.CanRead("glTF"u8, ".glb"));
    }

    [Fact]
    public void AQuad_IsTwoTriangles_WithItsNormals_AndItsUvsFlippedToATopLeftOrigin()
    {
        Model model = Read(Scene([Model(1, "Quad"), QuadMesh()], [(1, 0, null), (2, 1, null)]));

        ModelNode node = Assert.Single(model.Nodes);
        Assert.Equal("Quad", node.Name);
        Assert.Equal([0], model.SceneRoots);
        MeshPrimitive primitive = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Assert.Equal([Vector3.Zero, Vector3.UnitX, new Vector3(1, 1, 0), Vector3.UnitY], primitive.Positions.ToArray());
        Assert.Equal(Enumerable.Repeat(Vector3.UnitZ, 4), primitive.Normals.ToArray());
        Assert.Equal(
            [new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0)],
            Assert.Single(primitive.TexCoords).ToArray()
        );
        Assert.Equal([0u, 1u, 2u, 0u, 2u, 3u], primitive.Indices.ToArray());
        Assert.Null(primitive.Material);
        Assert.Empty(model.Report.Notes);
    }

    [Fact]
    public void ACompressedFile_WithWideOffsets_ReadsTheSame()
    {
        byte[] narrow = Scene([Model(1, "Quad"), QuadMesh()], [(1, 0, null), (2, 1, null)]);
        byte[] wide = Scene([Model(1, "Quad"), QuadMesh()], [(1, 0, null), (2, 1, null)], version: 7700, compress: true);

        MeshPrimitive expected = Read(narrow).Meshes[0].Primitives[0];
        MeshPrimitive actual = Read(wide).Meshes[0].Primitives[0];

        Assert.Equal(expected.Positions.ToArray(), actual.Positions.ToArray());
        Assert.Equal(expected.Indices.ToArray(), actual.Indices.ToArray());
        Assert.Equal(expected.TexCoords[0].ToArray(), actual.TexCoords[0].ToArray());
    }

    [Fact]
    public void ControlPointNormals_AndPolygonMaterials_GiveAPrimitivePerMaterial_InConnectionOrder()
    {
        FbxRecord mesh = Mesh(
            2,
            "Strip",
            [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 2, 0, 0, 2, 1, 0],
            [0, 1, ~2, 0, 2, ~3, 1, 4, 5, 2 ^ -1],
            Layer(
                "LayerElementNormal",
                "ByVertice",
                "Direct",
                "Normals",
                Enumerable.Repeat(new double[] { 0, 0, 1 }, 6).SelectMany(n => n).ToArray()
            ),
            Layer("LayerElementMaterial", "ByPolygon", "IndexToDirect", "Materials", new[] { 1, 1, 0 })
        );
        byte[] file = Scene(
            [Model(1, "Strip"), mesh, Material(10, "Red"), Material(11, "Blue")],
            [(1, 0, null), (2, 1, null), (10, 1, null), (11, 1, null)]
        );

        Model model = Read(file);

        IReadOnlyList<MeshPrimitive> primitives = model.Meshes[0].Primitives;
        Assert.Equal(2, primitives.Count);
        Assert.Equal("Red", model.Materials[primitives[0].Material!.Value].Name);
        Assert.Equal(2, primitives[0].Indices.Length / 3);
        Assert.Equal("Blue", model.Materials[primitives[1].Material!.Value].Name);
        Assert.Equal(2, primitives[1].Indices.Length / 3);
        Assert.All(
            primitives,
            primitive => Assert.All(primitive.Normals.ToArray(), normal => Assert.Equal(Vector3.UnitZ, normal))
        );
    }

    [Fact]
    public void ATransform_IsTranslationRotationAndScale_AndTheRestHoldsThem()
    {
        byte[] file = Scene(
            [
                Model(
                    1,
                    "Moved",
                    "Null",
                    Vector("Lcl Translation", 1, 2, 3),
                    Vector("Lcl Rotation", 0, 0, 90),
                    Vector("Lcl Scaling", 2, 2, 2)
                ),
            ],
            [(1, 0, null)]
        );

        ModelNode node = Assert.Single(Read(file).Nodes);

        AssertNear(new Vector3(1, 4, 3), Vector3.Transform(Vector3.UnitX, node.LocalTransform));
        NodeTransform rest = Assert.NotNull(node.Rest);
        AssertNear(new Vector3(1, 2, 3), rest.Translation);
        AssertNear(new Vector3(2, 2, 2), rest.Scale);
    }

    [Theory]
    [InlineData(0, 1, 0, 0)]
    [InlineData(5, 0, -1, 0)]
    public void TheRotationOrder_AppliesOnlyWhenRotationIsActive(int order, float x, float y, float z)
    {
        // XYZ turns +Z about X to -Y, then about Z to +X; ZYX leaves it about Z, then turns it about X to -Y.
        FbxRecord active = Model(
            1,
            "Active",
            "Null",
            Vector("Lcl Rotation", 90, 0, 90),
            Integer("RotationOrder", order),
            Integer("RotationActive", 1)
        );
        FbxRecord inactive = Model(2, "Inactive", "Null", Vector("Lcl Rotation", 90, 0, 90), Integer("RotationOrder", order));

        Model model = Read(Scene([active, inactive], [(1, 0, null), (2, 0, null)]));

        AssertNear(new Vector3(x, y, z), Vector3.Transform(Vector3.UnitZ, model.Nodes[0].LocalTransform));
        AssertNear(new Vector3(1, 0, 0), Vector3.Transform(Vector3.UnitZ, model.Nodes[1].LocalTransform));
    }

    [Fact]
    public void PreAndPostRotation_ApplyAroundTheLocalRotation_WhenRotationIsActive()
    {
        byte[] file = Scene(
            [
                Model(
                    1,
                    "Bone",
                    "LimbNode",
                    Vector("PreRotation", 0, 0, 90),
                    Vector("PostRotation", 0, 0, 45),
                    Vector("Lcl Rotation", 0, 0, 45),
                    Integer("RotationActive", 1)
                ),
            ],
            [(1, 0, null)]
        );

        ModelNode node = Assert.Single(Read(file).Nodes);

        // Rpost⁻¹ · R · Rpre about Z: -45° + 45° + 90° = 90°.
        AssertNear(Vector3.UnitY, Vector3.Transform(Vector3.UnitX, node.LocalTransform));
    }

    [Fact]
    public void ARotationPivot_RotatesAboutThePivot_AndAnOffsetMovesAfter()
    {
        byte[] file = Scene(
            [
                Model(
                    1,
                    "Door",
                    "Null",
                    Vector("RotationPivot", 1, 0, 0),
                    Vector("RotationOffset", 0, 0, 5),
                    Vector("Lcl Rotation", 0, 0, 90)
                ),
            ],
            [(1, 0, null)]
        );

        ModelNode node = Assert.Single(Read(file).Nodes);

        // The origin turns about (1, 0, 0) to (1, -1, 0), then moves by the offset.
        AssertNear(new Vector3(1, -1, 5), Vector3.Transform(Vector3.Zero, node.LocalTransform));
    }

    [Fact]
    public void AScalingPivot_ScalesAboutThePivot()
    {
        byte[] file = Scene(
            [Model(1, "Box", "Null", Vector("ScalingPivot", 1, 1, 1), Vector("Lcl Scaling", 2, 2, 2))],
            [(1, 0, null)]
        );

        AssertNear(new Vector3(-1, -1, -1), Vector3.Transform(Vector3.Zero, Assert.Single(Read(file).Nodes).LocalTransform));
    }

    [Fact]
    public void AGeometricTransform_MovesTheGeometry_NotTheChildren()
    {
        byte[] file = Scene(
            [Model(1, "Parent", "Mesh", Vector("GeometricTranslation", 0, 0, 7)), QuadMesh(), Model(3, "Child", "Null")],
            [(1, 0, null), (2, 1, null), (3, 1, null)]
        );

        Model model = Read(file);

        ModelNode parent = model.Nodes[0];
        Assert.Null(parent.Mesh);
        ModelNode geometry = model.Nodes.Single(node => node.Mesh is not null);
        Assert.Equal(0, geometry.Parent);
        AssertNear(new Vector3(0, 0, 7), geometry.LocalTransform.Translation);
        ModelNode child = model.Nodes.Single(node => node.Name == "Child");
        Assert.Equal(Matrix4x4.Identity, child.LocalTransform);
        Assert.Contains(IndexOf(model, child), parent.Children);
    }

    [Fact]
    public void AGeometricChild_LeavesTheNextModelsNodeAndMeshItsOwn()
    {
        byte[] file = Scene(
            [Model(1, "First", "Mesh", Vector("GeometricTranslation", 0, 0, 7)), QuadMesh(), Model(3, "Second"), QuadMesh(4)],
            [(1, 0, null), (2, 1, null), (3, 0, null), (4, 3, null)]
        );

        Model model = Read(file);

        Assert.Equal(["First", "Second", null], model.Nodes.Select(node => node.Name));
        Assert.NotNull(model.Nodes[1].Mesh);
        Assert.Equal(0, model.Nodes[2].Parent);
        Assert.NotNull(model.Nodes[2].Mesh);
    }

    [Fact]
    public void AZUpFileInCentimetres_GetsAConversionRoot_ToYUpMetres()
    {
        FbxRecord zUp = Properties70(
            Integer("UpAxis", 2),
            Integer("UpAxisSign", 1),
            Integer("FrontAxis", 1),
            Integer("FrontAxisSign", -1),
            Integer("CoordAxis", 0),
            Integer("CoordAxisSign", 1),
            Number("UnitScaleFactor", 1)
        );

        Model model = Read(Scene([Model(1, "Pole", "Null", Vector("Lcl Translation", 0, 0, 100))], [(1, 0, null)], zUp));

        int root = Assert.Single(model.SceneRoots);
        Assert.Null(model.Nodes[root].Name);
        int pole = IndexOf(model, model.Nodes.Single(node => node.Name == "Pole"));
        AssertNear(new Vector3(0, 1, 0), model.WorldTransform(pole).Translation);
    }

    [Fact]
    public void AYUpFileInMetres_HasNoConversionRoot()
    {
        Model model = Read(Scene([Model(1, "Pole", "Null")], [(1, 0, null)]));

        Assert.Equal([0], model.SceneRoots);
        Assert.Equal("Pole", model.Nodes[0].Name);
    }

    [Fact]
    public void AMaterial_IsReadAsBlendersExporterWritesIt()
    {
        FbxRecord material = Material(
            10,
            "Glass",
            Colour("DiffuseColor", 0.2, 0.4, 0.6),
            Number("DiffuseFactor", 1),
            Number("TransparencyFactor", 0.25),
            Number("Opacity", 0.75),
            Number("Shininess", 9),
            Number("ReflectionFactor", 0.5),
            Colour("EmissiveColor", 1, 0, 0),
            Number("EmissiveFactor", 2)
        );

        ModelMaterial read = Assert.Single(
            Read(Scene([Model(1, "Pane"), QuadMesh(), material], [(1, 0, null), (2, 1, null), (10, 1, null)])).Materials
        );

        Assert.Equal("Glass", read.Name);
        AssertNear(new Vector4(0.2f, 0.4f, 0.6f, 0.75f), read.BaseColorFactor);
        Assert.Equal(0.7f, read.RoughnessFactor, 5);
        Assert.Equal(0.5f, read.MetallicFactor, 5);
        AssertNear(new Vector3(2, 0, 0), read.EmissiveFactor);
        Assert.Equal(AlphaMode.Blend, read.AlphaMode);
    }

    [Fact]
    public void AnEmbeddedImage_IsTakenFromTheVideo_BeforeAnyFile()
    {
        byte[] file = Scene(
            [
                Model(1, "Pane"),
                QuadMesh(),
                Material(10, "Painted"),
                Texture(20, "Paint", @"C:\art\paint.png", "paint.png"),
                FbxTestFiles.Video(30, "Paint", Png),
            ],
            [(1, 0, null), (2, 1, null), (10, 1, null), (20, 10, "DiffuseColor"), (30, 20, null)]
        );

        Model model = Read(file, _ => throw new InvalidOperationException("No file is opened for an embedded image."));

        TextureSlot slot = Assert.NotNull(model.Materials[0].BaseColorTexture);
        ModelImage image = model.Images[model.Textures[slot.Texture].Image!.Value];
        Assert.Equal(Png, image.Data.ToArray());
        Assert.Equal("image/png", image.MimeType);
        Assert.Null(image.Uri);
    }

    [Fact]
    public void AnExternalImage_IsFoundAtItsRelativePath_ThenByNameBesideTheModel()
    {
        byte[] file = Scene(
            [
                Model(1, "Pane"),
                QuadMesh(),
                Material(10, "Painted"),
                Texture(20, "Near", @"C:\elsewhere\near.png", @"textures\near.png"),
                Texture(21, "Far", @"C:\elsewhere\far.png", @"..\lost\far.png"),
                Texture(22, "Gone", @"C:\elsewhere\gone.png", "gone.png"),
            ],
            [
                (1, 0, null),
                (2, 1, null),
                (10, 1, null),
                (20, 10, "DiffuseColor"),
                (21, 10, "NormalMap"),
                (22, 10, "EmissiveColor"),
            ]
        );
        var files = new Dictionary<string, byte[]> { ["textures/near.png"] = Png, ["far.png"] = Png };

        Model model = Read(file, path => files.TryGetValue(path, out byte[]? data) ? ByteSource.FromMemory(data) : null);

        Assert.Equal(["textures/near.png", "far.png", "gone.png"], model.Images.Select(image => image.Uri));
        Assert.Empty(model.Images[2].Data.ToArray());
        ModelLoadNote missing = Assert.Single(model.Report.Notes);
        Assert.Equal(ModelLoadNoteKind.MissingFile, missing.Kind);
        Assert.Contains("gone.png", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATextureWithoutASlot_IsReported()
    {
        byte[] file = Scene(
            [Model(1, "Pane"), QuadMesh(), Material(10, "Rough"), Texture(20, "Roughness", "", "rough.png")],
            [(1, 0, null), (2, 1, null), (10, 1, null), (20, 10, "ShininessExponent")]
        );

        ModelLoadNote note = Assert.Single(Read(file).Report.Notes);
        Assert.Equal(ModelLoadNoteKind.SkippedTexture, note.Kind);
    }

    [Fact]
    public void Cameras_AreReported_AndASkinWithoutBones_ABlendShapeWithoutChannels_AndAStackWithoutCurves_AddNothing()
    {
        byte[] file = Scene(
            [
                Model(1, "Body"),
                QuadMesh(),
                Model(3, "Eye", "Camera"),
                new FbxRecord("Deformer", 40L, "Skin\0\u0001Deformer", "Skin"),
                new FbxRecord("Deformer", 41L, "Smile\0\u0001Deformer", "BlendShape"),
                new FbxRecord("AnimationStack", 50L, "Walk\0\u0001AnimStack", ""),
            ],
            [(1, 0, null), (2, 1, null), (3, 0, null), (40, 2, null), (41, 2, null), (50, 0, null)]
        );

        Model model = Read(file);

        Assert.Single(model.Meshes);
        Assert.Empty(model.Skins);
        Assert.Empty(model.Animations);
        Assert.Equal(0, model.Meshes[0].TargetCount);
        Assert.Equal([ModelLoadNoteKind.SkippedCamera], model.Report.Notes.Select(note => note.Kind));
    }

    [Fact]
    public void TheRegistry_ReadsFbx()
    {
        Assert.Contains(ModelReaderRegistry.CreateDefault().Readers, reader => reader is FbxReader);
    }

    internal static Model Read(byte[] file, Func<string, IByteSource?>? resolve = null, ModelLimits? limits = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new FbxReader().Read(
            source,
            new ModelReadOptions { ResolveFile = resolve, Limits = limits ?? ModelLimits.Default }
        );
    }

    private static int IndexOf(Model model, ModelNode node) => model.Nodes.ToList().IndexOf(node);

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");

    private static void AssertNear(Vector4 expected, Vector4 actual) =>
        Assert.True(Vector4.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");
}
