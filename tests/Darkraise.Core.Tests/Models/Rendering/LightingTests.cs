using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

// A quad at z = -1 filling the view of a 90° camera at the origin, whose view space is model space; the rig is set
// per test, so a pixel is black exactly when no light reaches it.
public sealed class LightingTests
{
    private static readonly byte[] Black = [0, 0, 0, 255];

    [Theory]
    [InlineData(1f, true)]
    [InlineData(-1f, false)]
    public void Lighting_UsesTheInterpolatedVertexNormals(float normalZ, bool lit)
    {
        Model model = Quad(normals: Enumerable.Repeat(new Vector3(0, 0, normalZ), 4).ToArray());

        byte[] pixel = Centre(model, FromCamera());

        if (lit)
            Assert.True(pixel[0] > 200, $"red {pixel[0]}");
        else
            Assert.Equal(Black, pixel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lighting_UsesAFaceNormalTowardsTheViewerWithoutVertexNormalsOnEitherSide(bool backFace)
    {
        Model model = Quad(backFace: backFace);

        byte[] pixel = Centre(model, FromCamera());

        Assert.True(pixel[0] > 200, $"red {pixel[0]}");
    }

    [Fact]
    public void Lighting_FlipsTheVertexNormalsOfABackFace()
    {
        // Wound to face away from the camera, with normals that agree: seen from behind, both turn towards the viewer.
        Model model = Quad(normals: Enumerable.Repeat(-Vector3.UnitZ, 4).ToArray(), backFace: true);

        byte[] pixel = Centre(model, FromCamera());

        Assert.True(pixel[0] > 200, $"red {pixel[0]}");
    }

    // The quad's normals face the camera. A texel's red tilts the normal towards the tangent (the direction U grows
    // in), its green towards the image's up (V shrinks): V runs down the quad, so up is +Y. Texels are linear data.
    [Theory]
    [InlineData(255, 128, 128, true, false, 1f, 0f, 0f, true)]
    [InlineData(255, 128, 128, true, false, -1f, 0f, 0f, false)]
    [InlineData(255, 128, 128, false, false, 1f, 0f, 0f, false)]
    [InlineData(255, 128, 128, true, true, 1f, 0f, 0f, false)]
    [InlineData(128, 255, 128, true, false, 0f, 1f, 0f, true)]
    [InlineData(128, 255, 128, true, false, 0f, -1f, 0f, false)]
    [InlineData(128, 128, 255, true, false, 1f, 0f, 0.3f, true)]
    public void NormalMap_TiltsTheNormalInTheTangentFrame(
        byte red,
        byte green,
        byte blue,
        bool uAlongX,
        bool suppliedTangentsAlongMinusX,
        float lightX,
        float lightY,
        float lightZ,
        bool lit
    )
    {
        Model quad = Quad(
            normals: Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
            uAlongX: uAlongX,
            tangents: suppliedTangentsAlongMinusX ? Enumerable.Repeat(new Vector4(-1, 0, 0, 1), 4).ToArray() : null
        );
        Model model = WithTexture(quad, Png(red, green, blue), material =>
            material with
            {
                NormalTexture = new TextureSlot(0, 0),
            }
        );

        byte[] pixel = Centre(model, Directional(Vector3.Normalize(new Vector3(lightX, lightY, lightZ))));

        if (lit)
            Assert.True(pixel[0] > 20, $"red {pixel[0]}");
        else
            Assert.Equal(Black, pixel);
    }

    [Fact]
    public void NormalMap_KeepsTheImagesUpOnAMirroredInstance()
    {
        // Mirrored in X, the supplied tangent turns to -X; the image's up is still +Y only if W turns too.
        Model quad = Quad(
            normals: Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
            tangents: Enumerable.Repeat(new Vector4(1, 0, 0, 1), 4).ToArray()
        );
        Model textured = WithTexture(quad, Png(128, 255, 128), material =>
            material with
            {
                NormalTexture = new TextureSlot(0, 0),
            }
        );
        var mirrored = new Model
        {
            Meshes = textured.Meshes,
            Materials = textured.Materials,
            Textures = textured.Textures,
            Images = textured.Images,
            Nodes = [new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateScale(-1, 1, 1) }],
        };

        byte[] up = Centre(mirrored, Directional(Vector3.UnitY));
        byte[] down = Centre(mirrored, Directional(-Vector3.UnitY));

        Assert.True(up[0] > 20, $"red {up[0]}");
        Assert.Equal(Black, down);
    }

    [Fact]
    public void Emission_IsTheEmissiveTextureTimesItsFactorAddedUnlit()
    {
        Model model = WithTexture(Quad(), Png(200, 100, 50), material =>
            material with
            {
                EmissiveTexture = new TextureSlot(0, 0),
                EmissiveFactor = new Vector3(1, 0.5f, 1),
            }
        );

        byte[] pixel = Centre(model, new LightRig([], Vector3.Zero, Vector3.Zero, Vector3.UnitY));

        Assert.Equal(200, pixel[0]);
        Assert.InRange(pixel[1], Encoded(Linear(100) * 0.5f) - 1, Encoded(Linear(100) * 0.5f) + 1);
        Assert.Equal(50, pixel[2]);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0f)]
    public void Occlusion_DarkensAmbientLightByItsTexturesRedAndStrength(float strength)
    {
        var ambient = new LightRig([], Vector3.One, Vector3.One, Vector3.UnitY);
        Model model = WithTexture(Quad(), Png(0, 255, 255), material =>
            material with
            {
                OcclusionTexture = new TextureSlot(0, 0),
                OcclusionStrength = strength,
            }
        );

        byte[] occluded = Centre(model, ambient);
        byte[] open = Centre(Quad(), ambient);

        Assert.True(open[0] > 200);
        Assert.Equal(strength == 1 ? Black : open, occluded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MetallicRoughness_ReadsMetalnessFromBlueAndRoughnessFromGreen(bool metal)
    {
        Model model = WithTexture(Quad(), Png(0, 128, metal ? (byte)255 : (byte)0), material =>
            material with
            {
                BaseColorFactor = new Vector4(1, 0, 0, 1),
                MetallicFactor = 1,
                RoughnessFactor = 1,
                MetallicRoughnessTexture = new TextureSlot(0, 0),
            }
        );

        byte[] pixel = Centre(model, FromCamera());

        Assert.True(pixel[0] > 0);
        if (metal)
            Assert.Equal(new byte[] { 0, 0 }, pixel[1..3]);
        else
            Assert.True(pixel[1] > 0 && pixel[2] > 0);
    }

    [Theory]
    [InlineData(RenderMode.Shaded)]
    [InlineData(RenderMode.Unlit)]
    public void Mode_UnlitDrawsTheBaseColourWhateverTheLight(RenderMode mode)
    {
        MeshPrimitive quad = Quad().Meshes[0].Primitives[0];
        var model = new Model
        {
            Meshes = [new ModelMesh { Primitives = [quad] }],
            Nodes = [new ModelNode { Mesh = 0 }],
            Materials = [new ModelMaterial { BaseColorFactor = new Vector4(0.5f, 0.25f, 1, 1) }],
        };

        byte[] pixel = Centre(model, new LightRig([], Vector3.Zero, Vector3.Zero, Vector3.UnitY), mode);

        Assert.Equal(mode == RenderMode.Unlit ? new byte[] { 188, 137, 255, 255 } : Black, pixel);
    }

    // The default rig is exposed so that a matte surface facing the camera shows about its base colour: lighter
    // colours keep their shading instead of clipping to white.
    [Theory]
    [InlineData(0.2f)]
    [InlineData(0.5f)]
    [InlineData(0.8f)]
    public void DefaultRig_ShowsAMatteSurfaceFacingTheCameraAtAboutItsBaseColour(float baseColour)
    {
        Model quad = Quad(normals: Enumerable.Repeat(Vector3.UnitZ, 4).ToArray());
        var model = new Model
        {
            Meshes = quad.Meshes,
            Nodes = quad.Nodes,
            Materials =
            [
                quad.Materials[0] with
                {
                    BaseColorFactor = new Vector4(baseColour, baseColour, baseColour, 1),
                    RoughnessFactor = 1,
                },
            ],
        };

        byte[] pixel = Centre(model, LightRig.Default);

        Assert.InRange(Linear(pixel[1]), baseColour * 0.85f, baseColour * 1.15f);
    }

    private static LightRig FromCamera() => Directional(Vector3.UnitZ);

    private static LightRig Directional(Vector3 toLight) =>
        new([new RigLight(toLight, Vector3.One)], Vector3.Zero, Vector3.Zero, Vector3.UnitY);

    private static Model Quad(Vector3[]? normals = null, bool backFace = false, bool uAlongX = true, Vector4[]? tangents = null)
    {
        Vector3[] positions = [new(-2, -2, -1), new(2, -2, -1), new(2, 2, -1), new(-2, 2, -1)];
        var primitive = new MeshPrimitive
        {
            Positions = positions,
            Normals = normals,
            Tangents = tangents,
            TexCoords = [positions.Select(p => new Vector2(uAlongX ? (p.X + 2) / 4 : (2 - p.X) / 4, (2 - p.Y) / 4)).ToArray()],
            Indices = backFace ? new uint[] { 0, 2, 1, 0, 3, 2 } : new uint[] { 0, 1, 2, 0, 2, 3 },
            Material = 0,
        };
        return new Model
        {
            Meshes = [new ModelMesh { Primitives = [primitive] }],
            Nodes = [new ModelNode { Mesh = 0 }],
            Materials = [new ModelMaterial { MetallicFactor = 0, DoubleSided = backFace }],
        };
    }

    private static Model WithTexture(Model model, byte[] png, Func<ModelMaterial, ModelMaterial> use) =>
        new()
        {
            Meshes = model.Meshes,
            Nodes = model.Nodes,
            Materials = [use(model.Materials[0])],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Images = [new ModelImage { MimeType = "image/png", Data = png }],
        };

    private static byte[] Centre(Model model, LightRig rig, RenderMode mode = RenderMode.Shaded)
    {
        var renderer = new SoftwareRenderer { Rig = rig };
        using IPreparedModel prepared = renderer.Prepare(model);
        using PixelBuffer target = PixelBuffer.Allocate(8, 8, PixelFormat.Bgra8);
        renderer.Render(
            prepared,
            new ModelCamera
            {
                Position = Vector3.Zero,
                Target = -Vector3.UnitZ,
                VerticalFieldOfView = MathF.PI / 2,
            },
            target,
            new RenderOptions { Mode = mode }
        );
        ReadOnlySpan<byte> bgra = target.GetRow(0, 3).Slice(3 * 4, 4);
        return [bgra[2], bgra[1], bgra[0], bgra[3]];
    }

    private static byte[] Png(byte red, byte green, byte blue)
    {
        using var buffer = PixelBuffer.Allocate(1, 1, PixelFormat.Rgba8);
        Span<byte> row = buffer.GetRow(0, 0);
        (row[0], row[1], row[2], row[3]) = (red, green, blue, 255);
        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return stream.ToArray();
    }

    private static float Linear(byte encoded) => MathF.Pow(((encoded / 255f) + 0.055f) / 1.055f, 2.4f);

    private static int Encoded(float linear) => (int)MathF.Round(255 * ((1.055f * MathF.Pow(linear, 1 / 2.4f)) - 0.055f));
}
