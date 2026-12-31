using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Wavefront;

namespace Darkraise.Tests.Models;

public sealed class ObjReaderTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private const string Quad = """
        v 0 0 0
        v 1 0 0
        v 1 1 0
        v 0 1 0
        vt 0 0
        vt 1 0
        vt 1 1
        vt 0 1
        vn 0 0 1
        f 1/1/1 2/2/1 3/3/1 4/4/1
        """;

    [Fact]
    public void Read_LoadsAQuadAsTwoTrianglesWithItsUvsFlippedToATopLeftOrigin()
    {
        Model model = Read(Quad);

        ModelMesh mesh = Assert.Single(model.Meshes);
        MeshPrimitive primitive = Assert.Single(mesh.Primitives);
        Assert.Equal([Vector3.Zero, Vector3.UnitX, new Vector3(1, 1, 0), Vector3.UnitY], primitive.Positions.ToArray());
        Assert.Equal(
            [new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0)],
            Assert.Single(primitive.TexCoords).ToArray()
        );
        Assert.Equal(Enumerable.Repeat(Vector3.UnitZ, 4), primitive.Normals.ToArray());
        Assert.Equal([0u, 1u, 2u, 0u, 2u, 3u], primitive.Indices.ToArray());
        Assert.Null(primitive.Material);
        Assert.Equal(0, Assert.Single(model.Nodes).Mesh);
        Assert.Equal([0], model.SceneRoots);
        Assert.Empty(model.Report.Notes);
    }

    [Theory]
    [InlineData("f 1 2 3", false, false)]
    [InlineData("f 1/1 2/2 3/3", true, false)]
    [InlineData("f 1//1 2//1 3//1", false, true)]
    [InlineData("f -3/-3/-1 -2/-2/-1 -1/-1/-1", true, true)]
    [InlineData("f 1/1/1 2/2/1 3//1", false, true)]
    public void Read_TakesEveryCornerFormAndKeepsAnAttributeOnlyWhenEveryCornerHasIt(string face, bool uvs, bool normals)
    {
        Model model = Read($"v 0 0 0\nv 1 0 0\nv 0 1 0\nvt 0 0\nvt 1 0\nvt 0 1\nvn 0 0 1\n{face}\n");

        MeshPrimitive primitive = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Assert.Equal([Vector3.Zero, Vector3.UnitX, Vector3.UnitY], primitive.Positions.ToArray());
        Assert.Equal([0u, 1u, 2u], primitive.Indices.ToArray());
        Assert.Equal(uvs ? 1 : 0, primitive.TexCoords.Count);
        Assert.Equal(normals, !primitive.Normals.IsEmpty);
    }

    [Fact]
    public void Read_SharesACornerUsedByTwoFacesAndSplitsOneWithAnotherNormal()
    {
        Model model = Read(
            "v 0 0 0\nv 1 0 0\nv 0 1 0\nv 1 1 0\nvn 0 0 1\nvn 0 0 -1\nf 1//1 2//1 3//1\nf 2//1 4//1 3//1\nf 1//2 3//2 2//2\n"
        );

        MeshPrimitive primitive = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Assert.Equal(7, primitive.Positions.Length);
        Assert.Equal([0u, 1u, 2u, 1u, 3u, 2u, 4u, 5u, 6u], primitive.Indices.ToArray());
    }

    [Fact]
    public void Read_MakesAMeshAndANodePerGroupAndAPrimitivePerMaterial()
    {
        string obj = """
            v 0 0 0
            v 1 0 0
            v 0 1 0
            o first
            usemtl a
            f 1 2 3
            usemtl b
            f 1 2 3
            usemtl a
            f 3 2 1
            g second part
            f 1 2 3
            g empty
            """;

        Model model = Read(obj, files: new() { ["m.mtl"] = "newmtl a\nnewmtl b\n" }, mtllib: "m.mtl");

        Assert.Equal(["first", "second part"], model.Meshes.Select(mesh => mesh.Name));
        Assert.Equal([0, 1], model.Meshes[0].Primitives.Select(primitive => primitive.Material));
        Assert.Equal([0u, 1u, 2u, 2u, 1u, 0u], model.Meshes[0].Primitives[0].Indices.ToArray());
        Assert.Equal(0, Assert.Single(model.Meshes[1].Primitives).Material);
        Assert.Equal(["first", "second part"], model.Nodes.Select(node => node.Name));
        Assert.Equal([0, 1], model.Nodes.Select(node => node.Mesh!.Value));
        Assert.Equal([0, 1], model.SceneRoots);
    }

    [Fact]
    public void Read_TriangulatesAConcavePolygonWithTrianglesInsideIt()
    {
        // An L whose first corner sees past the reflex corner: a fan from it would leave the polygon.
        Model model = Read("v 2 1 0\nv 1 1 0\nv 1 2 0\nv 0 2 0\nv 0 0 0\nv 2 0 0\nf 1 2 3 4 5 6\n");

        MeshPrimitive primitive = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Vector3[] positions = primitive.Positions.ToArray();
        uint[] indices = primitive.Indices.ToArray();
        Assert.Equal(12, indices.Length);
        float total = 0;
        for (int i = 0; i < indices.Length; i += 3)
        {
            Vector3 a = positions[indices[i]],
                b = positions[indices[i + 1]],
                c = positions[indices[i + 2]];
            float signedArea = Vector3.Cross(b - a, c - a).Z / 2;
            Assert.True(signedArea > 0, $"triangle {i / 3} winds the wrong way or is degenerate ({signedArea})");
            total += signedArea;
        }

        Assert.Equal(3f, total, 1e-5f);
    }

    [Fact]
    public void Read_KeepsVertexColoursWrittenAfterThePosition()
    {
        Model model = Read("v 0 0 0 1 0 0\nv 1 0 0 0 1 0\nv 0 1 0 0 0 1\nf 1 2 3\n");

        MeshPrimitive primitive = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Assert.Equal([new Vector4(1, 0, 0, 1), new Vector4(0, 1, 0, 1), new Vector4(0, 0, 1, 1)], primitive.Colors.ToArray());
    }

    [Fact]
    public void Read_ReadsTheMaterialLibraryWithItsDiffuseTexture()
    {
        string mtl = """
            # a comment
            newmtl glass
            Kd 0.5 0.25 1
            Ke 0.1 0.2 0.3
            d 0.5
            map_Kd -s 2 2 1 -clamp on textures/my glass.png
            newmtl faded
            Kd 1 1 1
            Tr 0.75
            newmtl plain
            """;
        var files = new Dictionary<string, object> { ["lib.mtl"] = mtl, ["textures/my glass.png"] = PngSignature };

        Model model = Read("v 0 0 0\nv 1 0 0\nv 0 1 0\nusemtl glass\nf 1 2 3\n", files, "lib.mtl");

        Assert.Equal(["glass", "faded", "plain"], model.Materials.Select(material => material.Name));
        ModelMaterial glass = model.Materials[0];
        Assert.Equal(new Vector4(0.5f, 0.25f, 1, 0.5f), glass.BaseColorFactor);
        Assert.Equal(new Vector3(0.1f, 0.2f, 0.3f), glass.EmissiveFactor);
        Assert.Equal(AlphaMode.Blend, glass.AlphaMode);
        Assert.Equal(0, glass.MetallicFactor);
        Assert.Equal(1, glass.RoughnessFactor);
        Assert.Equal(new TextureSlot(0, 0), glass.BaseColorTexture);
        Assert.Equal(0.25f, model.Materials[1].BaseColorFactor.W, 1e-6f);
        Assert.Equal(AlphaMode.Opaque, model.Materials[2].AlphaMode);
        Assert.Null(model.Materials[2].BaseColorTexture);
        Assert.Equal(new ModelTexture(0, TextureSampler.Default), Assert.Single(model.Textures));
        ModelImage image = Assert.Single(model.Images);
        Assert.Equal("textures/my glass.png", image.Uri);
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(PngSignature, image.Data.ToArray());
        Assert.Equal(0, model.Meshes[0].Primitives[0].Material);
        Assert.Empty(model.Report.Notes);
    }

    [Fact]
    public void Read_SharesOneImageBetweenMaterialsNamingTheSameFile()
    {
        string mtl = "newmtl a\nmap_Kd t.png\nnewmtl b\nmap_Kd t.png\n";

        Model model = Read("v 0 0 0\n", new() { ["m.mtl"] = mtl, ["t.png"] = PngSignature }, "m.mtl");

        Assert.Single(model.Images);
        Assert.Single(model.Textures);
        Assert.Equal(model.Materials[0].BaseColorTexture, model.Materials[1].BaseColorTexture);
    }

    [Fact]
    public void Read_ToleratesAMissingLibraryTextureAndMaterialWithNotes()
    {
        Model model = Read(
            "mtllib gone.mtl\nmtllib m.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nusemtl nowhere\nf 1 2 3\nusemtl a\nf 1 2 3\n",
            new() { ["m.mtl"] = "newmtl a\nmap_Kd lost.png\nnewmtl b\nmap_Kd t.tga\n", ["t.tga"] = new byte[] { 0, 0, 2 } }
        );

        Assert.Equal([null, 0], model.Meshes[0].Primitives.Select(primitive => primitive.Material));
        Assert.Equal(2, model.Images.Count);
        Assert.True(model.Images[0].Data.IsEmpty);
        Assert.Equal(
            [ModelLoadNoteKind.MissingFile, ModelLoadNoteKind.MissingFile, ModelLoadNoteKind.UnsupportedImage],
            model.Report.Notes.Select(note => note.Kind)
        );
        Assert.Contains("gone.mtl", model.Report.Notes[0].Message, StringComparison.Ordinal);
        Assert.Contains("lost.png", model.Report.Notes[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ResolvesAnAbsoluteLibraryPathByItsFileNameBesideTheModel()
    {
        Model model = Read(
            "mtllib C:\\exports\\scene\\m.mtl\nmtllib /home/me/n.mtl\n",
            new() { ["m.mtl"] = "newmtl a\n", ["n.mtl"] = "newmtl b\n" }
        );

        Assert.Equal(["a", "b"], model.Materials.Select(material => material.Name));
    }

    [Fact]
    public void Read_LeavesOutLinesAndPointsWithANote()
    {
        Model model = Read("v 0 0 0\nv 1 0 0\nv 0 1 0\nl 1 2\np 3\nf 1 2 3\ng wire\nl 1 2 3\n");

        Assert.Single(model.Meshes);
        Assert.Equal(ModelLoadNoteKind.SkippedPrimitive, Assert.Single(model.Report.Notes).Kind);
    }

    [Fact]
    public void Read_JoinsContinuedLinesAndIgnoresCommentsUnknownStatementsAndCrLf()
    {
        Model model = Read("# head\r\nv 0 0 0\r\nv 1 0 0\r\nv 0 1 0\r\ns 1\r\ncstype bezier\r\nf 1 \\\r\n 2 3 # tail\r\n");

        Assert.Equal([0u, 1u, 2u], Assert.Single(Assert.Single(model.Meshes).Primitives).Indices.ToArray());
    }

    [Theory]
    [InlineData("v 0 0\n")]
    [InlineData("v 0 zero 0\n")]
    [InlineData("vt\n")]
    [InlineData("vn 0 0\n")]
    [InlineData("v 0 0 0\nf 1 1\n")]
    [InlineData("v 0 0 0\nf 1 1 2\n")]
    [InlineData("v 0 0 0\nf 0 1 1\n")]
    [InlineData("v 0 0 0\nf -2 1 1\n")]
    [InlineData("v 0 0 0\nf 1/2 1/1 1/1\n")]
    [InlineData("v 0 0 0\nvn 0 0 1\nf 1//2 1//1 1//1\n")]
    [InlineData("v 0 0 0\nf 1/x 1 1\n")]
    [InlineData("v 0 0 0\nf 99999999999 1 1\n")]
    public void Read_RefusesAMalformedStatement(string obj)
    {
        Assert.Throws<MalformedFileException>(() => Read(obj));
    }

    [Fact]
    public void Read_RefusesAnInputPastItsLimits()
    {
        string triangle = "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n";

        Assert.Throws<ModelLimitExceededException>(() => Read(triangle, limits: ModelLimits.Default with { MaxInputBytes = 8 }));
        Assert.Throws<ModelLimitExceededException>(() => Read(triangle, limits: ModelLimits.Default with { MaxVertices = 2 }));
        Assert.Throws<ModelLimitExceededException>(() =>
            Read("vt 0 0\nvt 0 0\nvt 0 0\n", limits: ModelLimits.Default with { MaxVertices = 2 })
        );
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(triangle + "f 1 2 3\n", limits: ModelLimits.Default with { MaxIndices = 5 })
        );
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(triangle + "o b\nf 1 2 3\n", limits: ModelLimits.Default with { MaxMeshes = 1 })
        );
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(triangle + "o b\nf 1 2 3\n", limits: ModelLimits.Default with { MaxNodes = 1 })
        );
        Assert.Throws<ModelLimitExceededException>(() =>
            Read("usemtl a\n" + triangle + "usemtl b\nf 1 2 3\n", limits: ModelLimits.Default with { MaxPrimitives = 1 })
        );
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(
                "v 0 0 0\n",
                new()
                {
                    ["m.mtl"] = "newmtl a\nmap_Kd a.png\nnewmtl b\nmap_Kd b.png\n",
                    ["a.png"] = PngSignature,
                    ["b.png"] = PngSignature,
                },
                "m.mtl",
                ModelLimits.Default with
                {
                    MaxImages = 1,
                }
            )
        );
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(
                "v 0 0 0\n",
                new() { ["m.mtl"] = "newmtl a\nmap_Kd a.png\n", ["a.png"] = PngSignature },
                "m.mtl",
                ModelLimits.Default with
                {
                    MaxImageBytes = 4,
                }
            )
        );
    }

    [Fact]
    public void Read_StopsWhenCancelled()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using IByteSource source = ByteSource.FromMemory(Encoding.UTF8.GetBytes(Quad));

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new ObjReader().Read(source, ModelReadOptions.Default, cancelled.Token)
        );
    }

    [Fact]
    public void CanRead_TakesTheObjExtensionOnly()
    {
        var reader = new ObjReader();

        Assert.True(reader.CanRead("v 0 0 0"u8, ".OBJ"));
        Assert.False(reader.CanRead("v 0 0 0"u8, ".txt"));
        Assert.False(reader.CanRead("v 0 0 0"u8, null));
        Assert.Equal(new[] { ".obj" }, reader.Format.Extensions);
        Assert.Contains(ModelReaderRegistry.CreateDefault().Readers, r => r is ObjReader);
    }

    [Fact]
    public void Read_TakesALibraryNamedAgainOnce_AndCountsMaterials()
    {
        string obj = string.Concat(Enumerable.Repeat("mtllib m.mtl\n", 3)) + "mtllib ./m.mtl\n";
        var files = new Dictionary<string, object> { ["m.mtl"] = "newmtl a\nnewmtl b\n", ["./m.mtl"] = "newmtl a\nnewmtl b\n" };

        Assert.Equal(4, Read(obj, files, limits: new ModelLimits { MaxMaterials = 4 }).Materials.Count);
        Assert.Throws<ModelLimitExceededException>(() => Read(obj, files, limits: new ModelLimits { MaxMaterials = 3 }));
    }

    [Fact]
    public void Read_KeepsAThousandNotes_OfALineOfLibraries()
    {
        Model model = Read("mtllib " + string.Join(' ', Enumerable.Range(0, 1_500)) + "\n");

        Assert.Equal(1_001, model.Report.Notes.Count);
        Assert.Equal("The material library '0' was not found.", model.Report.Notes[0].Message);
    }

    /// <summary>
    /// Reads <paramref name="obj"/>, with <paramref name="mtllib"/> as a first <c>mtllib</c> line when given, resolving
    /// external files from <paramref name="files"/> (a string is written as UTF-8).
    /// </summary>
    private static Model Read(
        string obj,
        Dictionary<string, object>? files = null,
        string? mtllib = null,
        ModelLimits? limits = null
    )
    {
        if (mtllib is not null)
            obj = $"mtllib {mtllib}\n{obj}";
        var options = new ModelReadOptions
        {
            Limits = limits ?? ModelLimits.Default,
            ResolveFile = path =>
                files is not null && files.TryGetValue(path, out object? content)
                    ? ByteSource.FromMemory(content as byte[] ?? Encoding.UTF8.GetBytes((string)content))
                    : null,
        };
        using IByteSource source = ByteSource.FromMemory(Encoding.UTF8.GetBytes(obj));
        return new ObjReader().Read(source, options);
    }
}
