using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using AlphaMode = Darkraise.Models.AlphaMode;

namespace Darkraise.Tests.Models.Rendering;

// Unlit quads filling the 8×8 view of a 90° camera at the origin; z is the quad's depth.
public sealed class AlphaTests
{
    [Theory]
    [InlineData(0.5f, false)]
    [InlineData(0.3f, true)]
    public void Mask_DiscardsPixelsBelowTheCutoffWithoutHidingWhatIsBehind(float cutoff, bool faintKept)
    {
        // Columns 0-3 sample an opaque texel, 4-7 one of alpha 0.4; the masked quad is nearer and drawn first.
        byte[] png = Png(2, 1, x => x == 0 ? (byte)255 : (byte)102);
        var mask = new ModelMaterial
        {
            BaseColorFactor = new Vector4(1, 0, 0, 1),
            BaseColorTexture = new TextureSlot(0, 0),
            AlphaMode = AlphaMode.Mask,
            AlphaCutoff = cutoff,
        };
        Model model = Scene(png, (Quad(-1), mask), (Quad(-2), Opaque(0, 1, 0)));

        using PixelBuffer target = Render(model);

        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(target, 2, 4));
        Assert.Equal(faintKept ? new byte[] { 255, 0, 0, 255 } : new byte[] { 0, 255, 0, 255 }, Pixel(target, 6, 4));
    }

    [Fact]
    public void Blend_MixesInLinearLightOverWhatIsBehindAndIsHiddenByWhatIsInFront()
    {
        Model model = Scene(
            null,
            (Quad(-1), Blended(1, 0, 0, 0.25f)),
            (Quad(-2), Opaque(0, 1, 0)),
            (Quad(-0.5f, -2, -0.5f), Opaque(0, 0, 1)),
            (Quad(-3, 0, 2), Blended(1, 1, 1, 0.5f))
        );

        using PixelBuffer target = Render(model);

        Assert.Equal(new byte[] { Srgb(0.25f), Srgb(0.75f), 0, 255 }, Pixel(target, 5, 4));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(target, 1, 4));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Blend_DrawsFarthestFirstWhateverTheSceneOrder(bool nearFirst)
    {
        var near = (Quad(-1), Blended(1, 0, 0, 0.5f));
        var far = (Quad(-2), Blended(0, 0, 1, 0.5f));
        Model model = nearFirst ? Scene(null, near, far) : Scene(null, far, near);

        using PixelBuffer target = Render(model, new RenderColor(255, 255, 255, 255));

        // Blue over white, then red over that.
        Assert.Equal(new byte[] { Srgb(0.5f + 0.25f), Srgb(0.25f), Srgb(0.25f + 0.25f), 255 }, Pixel(target, 4, 4));
    }

    [Fact]
    public void Blend_LeavesAPartlyCoveredPixelOverATransparentBackgroundPartlyTransparent()
    {
        Model model = Scene(null, (Quad(-1), Blended(1, 0, 0, 0.25f)));

        using PixelBuffer target = Render(model);

        Assert.Equal(new byte[] { 255, 0, 0, 64 }, Pixel(target, 4, 4));
    }

    [Fact]
    public void Opaque_IgnoresAlpha()
    {
        Model model = Scene(null, (Quad(-1), Opaque(1, 0, 0) with { BaseColorFactor = new Vector4(1, 0, 0, 0.25f) }));

        using PixelBuffer target = Render(model);

        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(target, 4, 4));
    }

    private static ModelMaterial Opaque(float r, float g, float b) => new() { BaseColorFactor = new Vector4(r, g, b, 1) };

    private static ModelMaterial Blended(float r, float g, float b, float alpha) =>
        new() { BaseColorFactor = new Vector4(r, g, b, alpha), AlphaMode = AlphaMode.Blend };

    // A quad at depth z spanning the whole view, or the columns from NDC x0 to x1.
    private static MeshPrimitive Quad(float z, float x0 = -2, float x1 = 2)
    {
        float s = -z;
        Vector3[] positions = [new(x0 * s, -2 * s, z), new(x1 * s, -2 * s, z), new(x1 * s, 2 * s, z), new(x0 * s, 2 * s, z)];
        return new MeshPrimitive
        {
            Positions = positions,
            TexCoords = [positions.Select(p => new Vector2((p.X / s) + 0.5f, 0.5f)).ToArray()],
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
        };
    }

    private static Model Scene(byte[]? png, params (MeshPrimitive Primitive, ModelMaterial Material)[] parts) =>
        new()
        {
            Meshes =
            [
                .. parts.Select(
                    (part, i) =>
                        new ModelMesh
                        {
                            Primitives =
                            [
                                new MeshPrimitive
                                {
                                    Positions = part.Primitive.Positions,
                                    TexCoords = part.Primitive.TexCoords,
                                    Indices = part.Primitive.Indices,
                                    Material = i,
                                },
                            ],
                        }
                ),
            ],
            Materials = [.. parts.Select(part => part.Material)],
            Nodes = [.. parts.Select((_, i) => new ModelNode { Mesh = i })],
            Textures = png is null
                ? []
                :
                [
                    new ModelTexture(
                        0,
                        new TextureSampler(
                            TextureFilter.Nearest,
                            TextureMinFilter.Nearest,
                            TextureWrap.ClampToEdge,
                            TextureWrap.ClampToEdge
                        )
                    ),
                ],
            Images = png is null ? [] : [new ModelImage { MimeType = "image/png", Data = png }],
        };

    private static PixelBuffer Render(Model model, RenderColor background = default)
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        PixelBuffer target = PixelBuffer.Allocate(8, 8, PixelFormat.Bgra8);
        renderer.Render(
            prepared,
            new ModelCamera
            {
                Position = Vector3.Zero,
                Target = -Vector3.UnitZ,
                VerticalFieldOfView = MathF.PI / 2,
            },
            target,
            new RenderOptions { Mode = RenderMode.Unlit, Background = background }
        );
        return target;
    }

    private static byte[] Png(int width, int height, Func<int, byte> alpha)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        Span<byte> row = buffer.GetRow(0, 0);
        for (int x = 0; x < width; x++)
            (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]) = ((byte)255, (byte)255, (byte)255, alpha(x));
        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return stream.ToArray();
    }

    private static byte[] Pixel(PixelBuffer target, int x, int y)
    {
        ReadOnlySpan<byte> bgra = target.GetRow(0, y).Slice(x * 4, 4);
        return [bgra[2], bgra[1], bgra[0], bgra[3]];
    }

    private static byte Srgb(float linear) => (byte)MathF.Round(255 * ((1.055f * MathF.Pow(linear, 1 / 2.4f)) - 0.055f));
}
