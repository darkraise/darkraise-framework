using System.Numerics;
using Darkraise.Models;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class GltfAccessorTests
{
    private static readonly byte[] FourPositions = Floats(0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0);

    [Fact]
    public void Read_ConvertsNormalizedIntegersAndReadsByteIndices()
    {
        byte[] buffer = Concat(
            FourPositions,
            [0, 255, 255, 0, 0, 0, 51, 255],
            UShorts(65535, 0, 0, 65535, 32768, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
            [0, 1, 2, 0, 2, 3, 0, 0]
        );
        MeshPrimitive primitive = Primitive(
            buffer,
            """
            { "attributes": { "POSITION": 0, "TEXCOORD_0": 1, "COLOR_0": 2 }, "indices": 3 }
            """,
            """
            { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5121, "normalized": true, "count": 4, "type": "VEC2" },
            { "bufferView": 2, "componentType": 5123, "normalized": true, "count": 4, "type": "VEC4" },
            { "bufferView": 3, "componentType": 5121, "count": 6, "type": "SCALAR" }
            """,
            """
            { "buffer": 0, "byteOffset": 0, "byteLength": 48 },
            { "buffer": 0, "byteOffset": 48, "byteLength": 8 },
            { "buffer": 0, "byteOffset": 56, "byteLength": 32 },
            { "buffer": 0, "byteOffset": 88, "byteLength": 6 }
            """
        );

        Assert.Equal(
            [new Vector2(0, 1), new Vector2(1, 0), new Vector2(0, 0), new Vector2(0.2f, 1)],
            primitive.TexCoords[0].ToArray()
        );
        Assert.Equal(new Vector4(1, 0, 0, 1), primitive.Colors.Span[0]);
        Assert.Equal(32768f / 65535f, primitive.Colors.Span[1].X, 6);
        Assert.Equal([0u, 1u, 2u, 0u, 2u, 3u], primitive.Indices.ToArray());
    }

    [Fact]
    public void Read_ConvertsSignedNormalizedIntegersClampingTheMinimum()
    {
        byte[] buffer = Concat(FourPositions, [127, 0x80, 0x81, 0, 0, 0, 0, 0]);
        MeshPrimitive primitive = Primitive(
            buffer,
            """{ "attributes": { "POSITION": 0, "TEXCOORD_0": 1 } }""",
            """
            { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5120, "normalized": true, "count": 4, "type": "VEC2" }
            """,
            """
            { "buffer": 0, "byteOffset": 0, "byteLength": 48 },
            { "buffer": 0, "byteOffset": 48, "byteLength": 8 }
            """
        );

        Assert.Equal(new Vector2(1, -1), primitive.TexCoords[0].Span[0]);
        Assert.Equal(-1f, primitive.TexCoords[0].Span[1].X);
    }

    [Fact]
    public void Read_ReadsInterleavedAttributesThroughTheViewsStride()
    {
        float[] interleaved = [0, 0, 0, 9, 1, 0, 0, 9, 1, 1, 0, 9, 0, 1, 0, 9];
        MeshPrimitive primitive = Primitive(
            Floats(interleaved),
            """{ "attributes": { "POSITION": 0, "TEXCOORD_0": 1 } }""",
            """
            { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3" },
            { "bufferView": 0, "byteOffset": 8, "componentType": 5126, "count": 4, "type": "VEC2" }
            """,
            """{ "buffer": 0, "byteLength": 64, "byteStride": 16 }"""
        );

        Assert.Equal(new Vector3(1, 1, 0), primitive.Positions.Span[2]);
        Assert.Equal(
            [new Vector2(0, 9), new Vector2(0, 9), new Vector2(0, 9), new Vector2(0, 9)],
            primitive.TexCoords[0].ToArray()
        );
    }

    [Fact]
    public void Read_AppliesASparseAccessorOverItsViewAndOverZeros()
    {
        byte[] buffer = Concat(FourPositions, UShorts(1, 3), Floats(5, 5, 5, 7, 7, 7), Floats(0.5f, 0.25f));
        MeshPrimitive primitive = Primitive(
            buffer,
            """{ "attributes": { "POSITION": 0, "TEXCOORD_0": 1 } }""",
            """
            { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3",
              "sparse": { "count": 2, "indices": { "bufferView": 1, "componentType": 5123 }, "values": { "bufferView": 2 } } },
            { "componentType": 5126, "count": 4, "type": "VEC2",
              "sparse": { "count": 1, "indices": { "bufferView": 1, "byteOffset": 2, "componentType": 5123 }, "values": { "bufferView": 3 } } }
            """,
            """
            { "buffer": 0, "byteOffset": 0, "byteLength": 48 },
            { "buffer": 0, "byteOffset": 48, "byteLength": 4 },
            { "buffer": 0, "byteOffset": 52, "byteLength": 24 },
            { "buffer": 0, "byteOffset": 76, "byteLength": 8 }
            """
        );

        Assert.Equal([Vector3.Zero, new Vector3(5), new Vector3(1, 1, 0), new Vector3(7)], primitive.Positions.ToArray());
        Assert.Equal([Vector2.Zero, Vector2.Zero, Vector2.Zero, new Vector2(0.5f, 0.25f)], primitive.TexCoords[0].ToArray());
    }

    [Fact]
    public void Read_KeepsEveryTextureCoordinateSetInOrder()
    {
        byte[] buffer = Concat(FourPositions, Floats(0, 0, 1, 0, 1, 1, 0, 1), Floats(2, 2, 3, 2, 3, 3, 2, 3));
        MeshPrimitive primitive = Primitive(
            buffer,
            """{ "attributes": { "POSITION": 0, "TEXCOORD_1": 2, "TEXCOORD_0": 1 } }""",
            """
            { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5126, "count": 4, "type": "VEC2" },
            { "bufferView": 2, "componentType": 5126, "count": 4, "type": "VEC2" }
            """,
            """
            { "buffer": 0, "byteOffset": 0, "byteLength": 48 },
            { "buffer": 0, "byteOffset": 48, "byteLength": 32 },
            { "buffer": 0, "byteOffset": 80, "byteLength": 32 }
            """
        );

        Assert.Equal(2, primitive.TexCoords.Count);
        Assert.Equal(new Vector2(1, 0), primitive.TexCoords[0].Span[1]);
        Assert.Equal(new Vector2(3, 2), primitive.TexCoords[1].Span[1]);
    }

    [Fact]
    public void Read_KeepsEightTextureCoordinateSetsAndReportsTheRest()
    {
        string sets = string.Join(", ", Enumerable.Range(0, 10).Select(set => $"\"TEXCOORD_{set}\": 1"));
        Model model = Read(
            OnePrimitive(
                Concat(FourPositions, Floats(0, 0, 1, 0, 1, 1, 0, 1)),
                $$"""
                "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0, {{sets}} } } ] } ],
                "accessors": [
                  { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3" },
                  { "bufferView": 1, "componentType": 5126, "count": 4, "type": "VEC2" }
                ],
                "bufferViews": [ { "buffer": 0, "byteLength": 48 }, { "buffer": 0, "byteOffset": 48, "byteLength": 32 } ]
                """
            )
        );

        Assert.Equal(8, model.Meshes[0].Primitives[0].TexCoords.Count);
        ModelLoadNote note = Assert.Single(model.Report.Notes);
        Assert.Equal(ModelLoadNoteKind.SkippedAttribute, note.Kind);
        Assert.Contains("TEXCOORD_8", note.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4, new uint[] { 0, 1, 2 })]
    [InlineData(5, new uint[] { 0, 1, 2, 2, 1, 3 })]
    [InlineData(6, new uint[] { 0, 1, 2, 0, 2, 3 })]
    public void Read_TurnsUnindexedTrianglesStripsAndFansIntoTriangleLists(int mode, uint[] expected)
    {
        MeshPrimitive primitive = Primitive(
            FourPositions,
            $$"""{ "attributes": { "POSITION": 0 }, "mode": {{mode}} }""",
            """{ "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3" }""",
            """{ "buffer": 0, "byteLength": 48 }"""
        );

        Assert.Equal(expected, primitive.Indices.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Read_LeavesOutPointAndLinePrimitivesAndReportsThem(int mode)
    {
        Model model = Read(
            OnePrimitive(
                FourPositions,
                $$"""
                "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 }, "mode": {{mode}} }, { "attributes": { "POSITION": 0 } } ] } ],
                "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3" } ],
                "bufferViews": [ { "buffer": 0, "byteLength": 48 } ]
                """
            )
        );

        Assert.Single(model.Meshes[0].Primitives);
        ModelLoadNote note = Assert.Single(model.Report.Notes);
        Assert.Equal(ModelLoadNoteKind.SkippedPrimitive, note.Kind);
    }

    private static MeshPrimitive Primitive(
        byte[] buffer,
        string primitive,
        string accessors,
        string views
    )
    {
        Model model = Read(
            OnePrimitive(
                buffer,
                $$"""
                "meshes": [ { "primitives": [ {{primitive}} ] } ],
                "accessors": [ {{accessors}} ],
                "bufferViews": [ {{views}} ]
                """
            )
        );
        return Assert.Single(model.Meshes[0].Primitives);
    }
}
