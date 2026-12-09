using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using Xunit;
using AlphaMode = Darkraise.Models.AlphaMode;
using EnginePixels = Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Models;

/// <summary>
/// The software renderer's images of procedural scenes against the references of <c>golden/models</c>: lighting and
/// sRGB output, perspective-correct mip-filtered texturing, alpha cutout and blend over a transparent background,
/// and normal maps. <c>DARKRAISE_MODEL_GOLDENS=record</c> rewrites the references in the source tree.
/// </summary>
public sealed class RenderGoldenTests
{
    private const string RecordVariable = "DARKRAISE_MODEL_GOLDENS";
    private const int Width = 160;
    private const int Height = 120;

    public static TheoryData<string> Scenes => ["materials", "textured-floor", "alpha", "normal-map"];

    [Fact]
    public void The_goldens_are_registered()
    {
        var assets = VerificationAssets.Locate();
        Assert.Contains(assets.Register.Assets, asset => asset.Id == "golden.models" && asset.PathGlob == "golden/models/**");
        Assert.Equal(ReferenceBasis.Self, assets.Tolerances.For("models", "software", BitDepth.Eight).Basis);
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void A_scene_renders_as_its_reference(string name)
    {
        (Model model, ModelCamera camera, RenderColor background) = Scene(name);
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        Assert.Empty(prepared.Report.Notes);
        using var target = EnginePixels.PixelBuffer.Allocate(Width, Height, EnginePixels.PixelFormat.Bgra8);
        renderer.Render(prepared, camera, target, new RenderOptions { Background = background, Supersampling = 2 });
        PixelBuffer actual = Rgba(target);

        var assets = VerificationAssets.Locate();
        string path = Path.Combine(assets.Root, "golden", "models", $"{name}.ref.png");
        if (Environment.GetEnvironmentVariable(RecordVariable) == "record")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Png.Encode(actual, path);
        }

        Assert.True(File.Exists(path), $"{path} is missing: run with {RecordVariable}=record to write it.");
        ImageDiffResult diff = ImageCompare.Diff(
            actual,
            Png.Decode(path),
            assets.Tolerances.For("models", "software", BitDepth.Eight)
        );
        Assert.True(
            diff.Pass,
            $"{name}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta:F3} ssim={diff.Ssim:F4} near {diff.WorstRegion}"
        );
    }

    private static (Model Model, ModelCamera Camera, RenderColor Background) Scene(string name) =>
        name switch
        {
            "materials" => Materials(),
            "textured-floor" => TexturedFloor(),
            "alpha" => Alpha(),
            "normal-map" => NormalMapped(),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    // Four spheres under the default rig: rough and smooth dielectrics, rough and smooth metals.
    private static (Model, ModelCamera, RenderColor) Materials()
    {
        ModelMaterial[] materials =
        [
            new()
            {
                BaseColorFactor = new Vector4(0.8f, 0.2f, 0.15f, 1),
                MetallicFactor = 0,
                RoughnessFactor = 0.9f,
            },
            new()
            {
                BaseColorFactor = new Vector4(0.15f, 0.45f, 0.8f, 1),
                MetallicFactor = 0,
                RoughnessFactor = 0.2f,
            },
            new()
            {
                BaseColorFactor = new Vector4(0.95f, 0.75f, 0.35f, 1),
                MetallicFactor = 1,
                RoughnessFactor = 0.6f,
            },
            new()
            {
                BaseColorFactor = new Vector4(0.9f, 0.9f, 0.92f, 1),
                MetallicFactor = 1,
                RoughnessFactor = 0.15f,
            },
        ];
        var model = new Model
        {
            Meshes = [.. materials.Select((_, i) => new ModelMesh { Primitives = [Sphere(24, 48, i)] })],
            Materials = materials,
            Nodes =
            [
                .. materials.Select(
                    (_, i) => new ModelNode { Mesh = i, LocalTransform = Matrix4x4.CreateTranslation((i * 2.2f) - 3.3f, 0, 0) }
                ),
            ],
        };
        var camera = new ModelCamera { Position = new Vector3(0, 1.5f, 9), Target = Vector3.Zero };
        return (model, camera, new RenderColor(24, 26, 30, 255));
    }

    // A checkered floor running to the horizon, its texture repeated forty times: near squares stay crisp, far ones
    // blend to grey through the mips.
    private static (Model, ModelCamera, RenderColor) TexturedFloor()
    {
        const float half = 40;
        var floor = new MeshPrimitive
        {
            Positions = new[]
            {
                new Vector3(-half, 0, half),
                new Vector3(half, 0, half),
                new Vector3(half, 0, -half),
                new Vector3(-half, 0, -half),
            },
            Normals = new[] { Vector3.UnitY, Vector3.UnitY, Vector3.UnitY, Vector3.UnitY },
            TexCoords = [new[] { new Vector2(0, 40), new Vector2(40, 40), new Vector2(40, 0), new Vector2(0, 0) }],
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
            Material = 0,
        };
        byte[] checker = EncodedPng(
            64,
            64,
            (x, y) =>
                ((x / 8) + (y / 8)) % 2 == 0
                    ? ((byte)230, (byte)225, (byte)210, (byte)255)
                    : ((byte)40, (byte)60, (byte)90, (byte)255)
        );
        var model = new Model
        {
            Meshes = [new ModelMesh { Primitives = [floor] }],
            Materials =
            [
                new ModelMaterial
                {
                    BaseColorTexture = new TextureSlot(0, 0),
                    MetallicFactor = 0,
                    RoughnessFactor = 0.8f,
                },
            ],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Images = [new ModelImage { MimeType = "image/png", Data = checker }],
            Nodes = [new ModelNode { Mesh = 0 }],
        };
        var camera = new ModelCamera { Position = new Vector3(0, 1.2f, 6), Target = new Vector3(0, 0, -4) };
        return (model, camera, new RenderColor(90, 120, 160, 255));
    }

    // Over a transparent background: an opaque panel, a panel cut out by a ring texture (mask), and two
    // half-transparent panels overlapping in front of both and past their edge (blend).
    private static (Model, ModelCamera, RenderColor) Alpha()
    {
        byte[] ring = EncodedPng(
            32,
            32,
            (x, y) =>
            {
                float r = MathF.Sqrt(((x - 15.5f) * (x - 15.5f)) + ((y - 15.5f) * (y - 15.5f)));
                return ((byte)250, (byte)200, (byte)60, r is > 7 and < 13 ? (byte)255 : (byte)0);
            }
        );
        var model = new Model
        {
            Meshes =
            [
                new ModelMesh { Primitives = [Panel(-1.6f, -1.2f, 0.4f, 1.2f, -1, 0)] },
                new ModelMesh { Primitives = [Panel(-0.6f, -1.2f, 1.8f, 1.2f, -0.5f, 1)] },
                new ModelMesh { Primitives = [Panel(-2.4f, -0.4f, 0.6f, 0.6f, 0, 2)] },
                new ModelMesh { Primitives = [Panel(-0.4f, -0.9f, 2.6f, 0.1f, 0.3f, 3)] },
            ],
            Materials =
            [
                new ModelMaterial { BaseColorFactor = new Vector4(0.2f, 0.5f, 0.3f, 1), MetallicFactor = 0 },
                new ModelMaterial
                {
                    BaseColorTexture = new TextureSlot(0, 0),
                    AlphaMode = AlphaMode.Mask,
                    MetallicFactor = 0,
                    DoubleSided = true,
                },
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(0.9f, 0.1f, 0.1f, 0.5f),
                    AlphaMode = AlphaMode.Blend,
                    MetallicFactor = 0,
                },
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(0.1f, 0.3f, 0.9f, 0.4f),
                    AlphaMode = AlphaMode.Blend,
                    MetallicFactor = 0,
                },
            ],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Images = [new ModelImage { MimeType = "image/png", Data = ring }],
            Nodes = [.. Enumerable.Range(0, 4).Select(i => new ModelNode { Mesh = i })],
        };
        var camera = new ModelCamera { Position = new Vector3(0.6f, 0.4f, 5), Target = new Vector3(0, 0, -0.3f) };
        return (model, camera, default);
    }

    // A panel turned towards the key light whose normal map raises a grid of domes; without the map it is flat.
    private static (Model, ModelCamera, RenderColor) NormalMapped()
    {
        byte[] domes = EncodedPng(
            64,
            64,
            (x, y) =>
            {
                float dx = ((x % 16) - 7.5f) / 6;
                float dy = ((y % 16) - 7.5f) / 6;
                float r2 = (dx * dx) + (dy * dy);
                Vector3 n = r2 < 1 ? Vector3.Normalize(new Vector3(dx, -dy, MathF.Sqrt(1 - r2) + 0.3f)) : Vector3.UnitZ;
                return (
                    (byte)MathF.Round((n.X * 127.5f) + 127.5f),
                    (byte)MathF.Round((n.Y * 127.5f) + 127.5f),
                    (byte)MathF.Round((n.Z * 127.5f) + 127.5f),
                    (byte)255
                );
            }
        );
        MeshPrimitive flat = Panel(-2, -1.5f, 2, 1.5f, 0, 0);
        var panel = new MeshPrimitive
        {
            Positions = flat.Positions,
            Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
            Tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) },
            TexCoords = flat.TexCoords,
            Indices = flat.Indices,
            Material = 0,
        };
        var model = new Model
        {
            Meshes = [new ModelMesh { Primitives = [panel] }],
            Materials =
            [
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(0.7f, 0.7f, 0.75f, 1),
                    MetallicFactor = 0,
                    RoughnessFactor = 0.35f,
                    NormalTexture = new TextureSlot(0, 0),
                },
            ],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Images = [new ModelImage { MimeType = "image/png", Data = domes }],
            Nodes =
            [
                new ModelNode
                {
                    Mesh = 0,
                    LocalTransform = Matrix4x4.CreateRotationY(-0.35f) * Matrix4x4.CreateRotationX(-0.25f),
                },
            ],
        };
        var camera = new ModelCamera { Position = new Vector3(0, 0, 5.5f), Target = Vector3.Zero };
        return (model, camera, new RenderColor(24, 26, 30, 255));
    }

    // Counter-clockwise from +Z at depth z, with UVs whose V grows downwards, as glTF's do.
    private static MeshPrimitive Panel(float x0, float y0, float x1, float y1, float z, int material) =>
        new()
        {
            Positions = new[] { new Vector3(x0, y0, z), new Vector3(x1, y0, z), new Vector3(x1, y1, z), new Vector3(x0, y1, z) },
            TexCoords = [new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0) }],
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
            Material = material,
        };

    private static MeshPrimitive Sphere(int rings, int segments, int material)
    {
        var positions = new Vector3[(rings + 1) * (segments + 1)];
        for (int r = 0; r <= rings; r++)
        {
            float theta = MathF.PI * r / rings;
            for (int s = 0; s <= segments; s++)
            {
                float phi = 2 * MathF.PI * s / segments;
                positions[(r * (segments + 1)) + s] = new Vector3(
                    MathF.Sin(theta) * MathF.Cos(phi),
                    MathF.Cos(theta),
                    -MathF.Sin(theta) * MathF.Sin(phi)
                );
            }
        }

        var indices = new uint[rings * segments * 6];
        int i = 0;
        for (int r = 0; r < rings; r++)
        for (int s = 0; s < segments; s++)
        {
            uint a = (uint)((r * (segments + 1)) + s);
            uint b = a + (uint)segments + 1;
            (indices[i], indices[i + 1], indices[i + 2]) = (a, b, a + 1);
            (indices[i + 3], indices[i + 4], indices[i + 5]) = (a + 1, b, b + 1);
            i += 6;
        }

        return new MeshPrimitive
        {
            Positions = positions,
            Normals = positions,
            Indices = indices,
            Material = material,
        };
    }

    private static byte[] EncodedPng(int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        using var buffer = EnginePixels.PixelBuffer.Allocate(width, height, EnginePixels.PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
                (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]) = pixel(x, y);
        }

        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return stream.ToArray();
    }

    private static PixelBuffer Rgba(EnginePixels.PixelBuffer bgra)
    {
        var rgba = PixelBuffer.Allocate(bgra.Width, bgra.Height, 4, BitDepth.Eight);
        for (int y = 0; y < bgra.Height; y++)
        {
            ReadOnlySpan<byte> row = bgra.GetRow(0, y);
            for (int x = 0; x < bgra.Width; x++)
            {
                rgba.SetSample(x, y, 0, row[(x * 4) + 2]);
                rgba.SetSample(x, y, 1, row[(x * 4) + 1]);
                rgba.SetSample(x, y, 2, row[x * 4]);
                rgba.SetSample(x, y, 3, row[(x * 4) + 3]);
            }
        }

        return rgba;
    }
}
