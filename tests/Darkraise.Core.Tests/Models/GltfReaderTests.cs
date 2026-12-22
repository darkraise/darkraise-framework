using System.Numerics;
using Darkraise.Models;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class GltfReaderTests
{
    private static readonly byte[] TriangleBuffer = Concat(
        UShorts(0, 1, 2, 0),
        Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
        Floats(1, 0, 0, 0, 1, 0, 0, 0, 1)
    );

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    [Fact]
    public void Read_LoadsATriangleWhoseBufferIsADataUri()
    {
        Model model = Read(
            OnePrimitive(
                TriangleBuffer,
                """
                "meshes": [ { "name": "tri", "primitives": [ { "attributes": { "POSITION": 1, "COLOR_0": 2 }, "indices": 0 } ] } ],
                "accessors": [
                  { "bufferView": 0, "componentType": 5123, "count": 3, "type": "SCALAR" },
                  { "bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3" },
                  { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC3" }
                ],
                "bufferViews": [
                  { "buffer": 0, "byteOffset": 0, "byteLength": 6 },
                  { "buffer": 0, "byteOffset": 8, "byteLength": 36 },
                  { "buffer": 0, "byteOffset": 44, "byteLength": 36 }
                ]
                """
            )
        );

        MeshPrimitive primitive = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Assert.Equal("tri", model.Meshes[0].Name);
        Assert.Equal([Vector3.Zero, Vector3.UnitX, Vector3.UnitY], primitive.Positions.ToArray());
        Assert.Equal([0u, 1u, 2u], primitive.Indices.ToArray());
        Assert.Equal([new Vector4(1, 0, 0, 1), new Vector4(0, 1, 0, 1), new Vector4(0, 0, 1, 1)], primitive.Colors.ToArray());
        Assert.True(primitive.Normals.IsEmpty);
        Assert.Empty(primitive.TexCoords);
        Assert.Null(primitive.Material);
        Assert.Equal([0], model.SceneRoots);
        Assert.Equal(0, model.Nodes[0].Mesh);
        Assert.Empty(model.Report.Notes);
    }

    [Fact]
    public void Read_LoadsATexturedQuadFromAGlbWithItsMaterialSamplerAndImage()
    {
        byte[] binary = Concat(
            UShorts(0, 1, 2, 0, 2, 3),
            Floats(-1, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1, 0),
            Floats(0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1),
            Floats(0, 1, 1, 1, 1, 0, 0, 0),
            PngSignature
        );
        Model model = Read(
            Glb(
                """
                {
                  "asset": { "version": "2.0" },
                  "scene": 0,
                  "scenes": [ { "nodes": [ 0 ] } ],
                  "nodes": [ { "name": "quad", "mesh": 0 } ],
                  "meshes": [ { "primitives": [ { "attributes": { "POSITION": 1, "NORMAL": 2, "TEXCOORD_0": 3 }, "indices": 0, "material": 0 } ] } ],
                  "materials": [ {
                    "name": "picture",
                    "pbrMetallicRoughness": { "baseColorFactor": [ 1, 0.5, 0.25, 1 ], "baseColorTexture": { "index": 0 }, "metallicFactor": 0, "roughnessFactor": 0.5 },
                    "normalTexture": { "index": 0, "texCoord": 1, "scale": 2 },
                    "occlusionTexture": { "index": 0, "strength": 0.5 },
                    "emissiveFactor": [ 1, 1, 0 ],
                    "alphaMode": "MASK", "alphaCutoff": 0.25, "doubleSided": true
                  } ],
                  "textures": [ { "sampler": 0, "source": 0 } ],
                  "samplers": [ { "magFilter": 9728, "minFilter": 9986, "wrapS": 33071, "wrapT": 33648 } ],
                  "images": [ { "name": "pic", "bufferView": 4, "mimeType": "image/png" } ],
                  "accessors": [
                    { "bufferView": 0, "componentType": 5123, "count": 6, "type": "SCALAR" },
                    { "bufferView": 1, "componentType": 5126, "count": 4, "type": "VEC3" },
                    { "bufferView": 2, "componentType": 5126, "count": 4, "type": "VEC3" },
                    { "bufferView": 3, "componentType": 5126, "count": 4, "type": "VEC2" }
                  ],
                  "bufferViews": [
                    { "buffer": 0, "byteOffset": 0, "byteLength": 12 },
                    { "buffer": 0, "byteOffset": 12, "byteLength": 48 },
                    { "buffer": 0, "byteOffset": 60, "byteLength": 48 },
                    { "buffer": 0, "byteOffset": 108, "byteLength": 32 },
                    { "buffer": 0, "byteOffset": 140, "byteLength": 12 }
                  ],
                  "buffers": [ { "byteLength": 152 } ]
                }
                """,
                binary
            )
        );

        MeshPrimitive primitive = model.Meshes[0].Primitives[0];
        Assert.Equal([0u, 1u, 2u, 0u, 2u, 3u], primitive.Indices.ToArray());
        Assert.All(primitive.Normals.ToArray(), normal => Assert.Equal(Vector3.UnitZ, normal));
        Assert.Equal(
            [new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0)],
            Assert.Single(primitive.TexCoords).ToArray()
        );
        Assert.Equal(0, primitive.Material);

        ModelMaterial material = Assert.Single(model.Materials);
        Assert.Equal("picture", material.Name);
        Assert.Equal(new Vector4(1, 0.5f, 0.25f, 1), material.BaseColorFactor);
        Assert.Equal(new TextureSlot(0, 0), material.BaseColorTexture);
        Assert.Equal(0f, material.MetallicFactor);
        Assert.Equal(0.5f, material.RoughnessFactor);
        Assert.Null(material.MetallicRoughnessTexture);
        Assert.Equal(new TextureSlot(0, 1), material.NormalTexture);
        Assert.Equal(2f, material.NormalScale);
        Assert.Equal(new TextureSlot(0, 0), material.OcclusionTexture);
        Assert.Equal(0.5f, material.OcclusionStrength);
        Assert.Equal(new Vector3(1, 1, 0), material.EmissiveFactor);
        Assert.Equal(AlphaMode.Mask, material.AlphaMode);
        Assert.Equal(0.25f, material.AlphaCutoff);
        Assert.True(material.DoubleSided);

        ModelTexture texture = Assert.Single(model.Textures);
        Assert.Equal(0, texture.Image);
        Assert.Equal(
            new TextureSampler(
                TextureFilter.Nearest,
                TextureMinFilter.NearestMipmapLinear,
                TextureWrap.ClampToEdge,
                TextureWrap.MirroredRepeat
            ),
            texture.Sampler
        );

        ModelImage image = Assert.Single(model.Images);
        Assert.Equal("pic", image.Name);
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(PngSignature, image.Data.ToArray());
        Assert.Equal("quad", model.Nodes[0].Name);
    }

    [Fact]
    public void Read_GivesAMaterialAndASamplerTheirDefaults()
    {
        Model model = Read(
            Json(
                """
                {
                  "asset": { "version": "2.0" },
                  "materials": [ { } ],
                  "textures": [ { } ]
                }
                """
            )
        );

        ModelMaterial material = Assert.Single(model.Materials);
        Assert.Equal(Vector4.One, material.BaseColorFactor);
        Assert.Equal(1f, material.MetallicFactor);
        Assert.Equal(1f, material.RoughnessFactor);
        Assert.Equal(Vector3.Zero, material.EmissiveFactor);
        Assert.Equal(AlphaMode.Opaque, material.AlphaMode);
        Assert.Equal(0.5f, material.AlphaCutoff);
        Assert.False(material.DoubleSided);
        Assert.Null(material.BaseColorTexture);

        ModelTexture texture = Assert.Single(model.Textures);
        Assert.Null(texture.Image);
        Assert.Equal(TextureSampler.Default, texture.Sampler);
        Assert.Equal(
            new TextureSampler(TextureFilter.Linear, TextureMinFilter.LinearMipmapLinear, TextureWrap.Repeat, TextureWrap.Repeat),
            TextureSampler.Default
        );
    }

    [Fact]
    public void Read_BuildsTheNodeTreeWithMatrixAndTrsTransforms()
    {
        Model model = Read(
            Json(
                """
                {
                  "asset": { "version": "2.0" },
                  "scene": 1,
                  "scenes": [ { "nodes": [ 2 ] }, { "nodes": [ 0 ] } ],
                  "nodes": [
                    { "name": "root", "children": [ 1 ], "matrix": [ 1,0,0,0, 0,1,0,0, 0,0,1,0, 10,20,30,1 ] },
                    { "name": "child", "translation": [ 1, 0, 0 ], "rotation": [ 0, 0, 0.70710677, 0.70710677 ], "scale": [ 2, 2, 2 ] },
                    { "name": "other" }
                  ]
                }
                """
            )
        );

        Assert.Equal([0], model.SceneRoots);
        Assert.Equal(-1, model.Nodes[0].Parent);
        Assert.Equal([1], model.Nodes[0].Children);
        Assert.Equal(0, model.Nodes[1].Parent);
        Assert.Null(model.Nodes[1].Mesh);
        Assert.Equal(Matrix4x4.CreateTranslation(10, 20, 30), model.Nodes[0].LocalTransform);

        // The child scales by 2, turns 90 degrees about Z, moves 1 along X, then the root moves it by (10, 20, 30).
        Vector3 point = Vector3.Transform(Vector3.UnitX, model.WorldTransform(1));
        Assert.Equal(11f, point.X, 4);
        Assert.Equal(22f, point.Y, 4);
        Assert.Equal(30f, point.Z, 4);
    }

    [Fact]
    public void Read_MakesEveryParentlessNodeARootWhenThereIsNoScene()
    {
        Model model = Read(
            Json(
                """
                {
                  "asset": { "version": "2.0" },
                  "nodes": [ { "children": [ 2 ] }, { }, { } ]
                }
                """
            )
        );

        Assert.Equal([0, 1], model.SceneRoots);
    }
}
