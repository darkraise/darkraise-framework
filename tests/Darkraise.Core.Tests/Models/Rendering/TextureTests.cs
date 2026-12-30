using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

// A screen-filling quad at z = -1 seen by a 90° camera at the origin: in an 8×8 image, pixel (x, y) is sampled at
// UV ((x + 0.5) / 8, (y + 0.5) / 8) when the quad spans UV 0 to 1, (0, 0) at the image's top-left.
public sealed class TextureTests
{
    [Fact]
    public void Texture_MapsEachTexelToThePixelItCoversWithItsSrgbValueKept()
    {
        byte[] png = Png(8, 8, (x, y) => ((byte)(x * 32), (byte)(y * 32), (byte)(200 - x - y), 255));
        Model model = TexturedQuad(png, TextureSampler.Default);

        using PixelBuffer target = Render(model);

        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            Assert.Equal(new byte[] { (byte)(x * 32), (byte)(y * 32), (byte)(200 - x - y), 255 }, Pixel(target, x, y));
    }

    [Theory]
    [InlineData(TextureFilter.Linear)]
    [InlineData(TextureFilter.Nearest)]
    public void Texture_MagnifiesWithTheSamplersFilterBlendingInLinearLight(TextureFilter filter)
    {
        // A black and a white texel stretched over eight pixels: pixels 3 and 4 sit 0.375 and 0.625 of the way across.
        byte[] png = Png(
            2,
            1,
            (x, _) => x == 0 ? ((byte)0, (byte)0, (byte)0, (byte)255) : ((byte)255, (byte)255, (byte)255, (byte)255)
        );
        var sampler = new TextureSampler(
            filter,
            TextureMinFilter.LinearMipmapLinear,
            TextureWrap.ClampToEdge,
            TextureWrap.ClampToEdge
        );
        Model model = TexturedQuad(png, sampler);

        using PixelBuffer target = Render(model);

        Assert.Equal(filter == TextureFilter.Linear ? Srgb(0.375f) : 0, Pixel(target, 3, 4)[0]);
        Assert.Equal(filter == TextureFilter.Linear ? Srgb(0.625f) : 255, Pixel(target, 4, 4)[0]);
    }

    [Theory]
    [InlineData(TextureWrap.Repeat, "RRGGRRGG")]
    [InlineData(TextureWrap.ClampToEdge, "RRGGGGGG")]
    [InlineData(TextureWrap.MirroredRepeat, "RRGGGGRR")]
    public void Texture_WrapsCoordinatesPastTheEdgeAsTheSamplerSays(TextureWrap wrap, string expected)
    {
        byte[] png = Png(
            2,
            1,
            (x, _) => x == 0 ? ((byte)255, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)255, (byte)0, (byte)255)
        );
        var sampler = new TextureSampler(TextureFilter.Nearest, TextureMinFilter.Nearest, wrap, wrap);
        Model model = TexturedQuad(png, sampler, uScale: 2);

        using PixelBuffer target = Render(model);

        string row = string.Concat(Enumerable.Range(0, 8).Select(x => Pixel(target, x, 4)[0] == 255 ? 'R' : 'G'));
        Assert.Equal(expected, row);
    }

    [Theory]
    [InlineData(TextureMinFilter.LinearMipmapLinear)]
    [InlineData(TextureMinFilter.Linear)]
    public void Texture_MinifiesThroughMipLevelsAveragedInLinearLight(TextureMinFilter filter)
    {
        // Vertical stripes, two white texels in every eight, minified eightfold: each pixel covers one period, whose
        // linear average is 0.25; the full-size image under each pixel centre is black.
        byte[] png = Png(
            64,
            64,
            (x, _) => x % 8 < 2 ? ((byte)255, (byte)255, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0, (byte)255)
        );
        var sampler = new TextureSampler(TextureFilter.Linear, filter, TextureWrap.Repeat, TextureWrap.Repeat);
        Model model = TexturedQuad(png, sampler);

        using PixelBuffer target = Render(model);

        for (int x = 0; x < 8; x++)
            Assert.Equal(filter == TextureMinFilter.Linear ? 0 : Srgb(0.25f), Pixel(target, x, 2)[0]);
    }

    [Fact]
    public void Texture_IsSampledWithTheTexCoordSetItsSlotNames()
    {
        byte[] png = Png(
            2,
            1,
            (x, _) => x == 0 ? ((byte)255, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)255, (byte)0, (byte)255)
        );
        var nearest = new TextureSampler(TextureFilter.Nearest, TextureMinFilter.Nearest, TextureWrap.Repeat, TextureWrap.Repeat);
        Model model = TexturedQuad(png, nearest, texCoord: 1);

        using PixelBuffer target = Render(model);

        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(target, 4, 4));
    }

    [Fact]
    public void Prepare_DrawsWithoutATextureItCannotDecodeOrSampleAndReportsIt()
    {
        Model textured = TexturedQuad([1, 2, 3, 4], TextureSampler.Default);
        var model = new Model
        {
            Meshes = textured.Meshes,
            Nodes = textured.Nodes,
            Textures = textured.Textures,
            Images = textured.Images,
            Materials = [textured.Materials[0] with { BaseColorFactor = new Vector4(1, 0, 0, 1) }],
        };
        Model farSet = TexturedQuad(Png(1, 1, (_, _) => (0, 0, 255, 255)), TextureSampler.Default, texCoord: 2);
        var renderer = new SoftwareRenderer();

        using IPreparedModel undecodable = renderer.Prepare(model);
        using IPreparedModel unsampled = renderer.Prepare(farSet);
        using PixelBuffer target = Render(model);

        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(target, 4, 4));
        Assert.Equal(ModelLoadNoteKind.UndecodableImage, Assert.Single(undecodable.Report.Notes).Kind);
        Assert.Equal(ModelLoadNoteKind.SkippedAttribute, Assert.Single(unsampled.Report.Notes).Kind);
    }

    [Fact]
    public void Texture_ChoosesTheMipLevelFromThePerspectiveFootprint()
    {
        // The receding wall z = -1 - x, with u = K (x + 0.5) / 1.5 and v = K (y + 2) / 4, under a one-texel checker
        // whose level 0 is black or white and every smaller level grey. The pixel at NDC (s, t) sees x = s / (1 - s),
        // y = t (1 + x), so its footprint in texels follows from the derivatives below.
        const int size = 64;
        const int texels = 256;
        const float k = 0.5f;
        byte[] png = Png(
            texels,
            texels,
            (x, y) => (x + y) % 2 == 0 ? ((byte)0, (byte)0, (byte)0, (byte)255) : ((byte)255, (byte)255, (byte)255, (byte)255)
        );
        var sampler = new TextureSampler(
            TextureFilter.Nearest,
            TextureMinFilter.NearestMipmapNearest,
            TextureWrap.Repeat,
            TextureWrap.Repeat
        );
        Vector3[] positions = [new(-0.5f, -2, -0.5f), new(1, -2, -2), new(1, 2, -2), new(-0.5f, 2, -0.5f)];
        var wall = new MeshPrimitive
        {
            Positions = positions,
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
            TexCoords = [positions.Select(p => new Vector2(k * (p.X + 0.5f) / 1.5f, k * (p.Y + 2) / 4)).ToArray()],
            Material = 0,
        };
        var model = new Model
        {
            Meshes = [new ModelMesh { Primitives = [wall] }],
            Nodes = [new ModelNode { Mesh = 0 }],
            Materials = [new ModelMaterial { BaseColorTexture = new TextureSlot(0, 0) }],
            Textures = [new ModelTexture(0, sampler)],
            Images = [new ModelImage { MimeType = "image/png", Data = png }],
        };

        using PixelBuffer target = Render(model, size);

        int checkedPixels = 0;
        for (int py = 0; py < size; py++)
        for (int px = 0; px < size; px++)
        {
            double s = -1 + ((px + 0.5) * 2 / size);
            double t = 1 - ((py + 0.5) * 2 / size);
            if (s > 0.45)
                continue;
            double x = s / (1 - s);
            double dxds = 1 / ((1 - s) * (1 - s));
            double pixel = 2.0 / size;
            double uAcross = k / 1.5 * dxds * pixel * texels;
            double vAcross = k / 4 * t * dxds * pixel * texels;
            double vDown = k / 4 * (1 + x) * pixel * texels;
            double lod = Math.Log2(Math.Max(Math.Sqrt((uAcross * uAcross) + (vAcross * vAcross)), vDown));
            if (Math.Abs(lod - 0.5) < 0.15)
                continue;
            byte red = Pixel(target, px, py)[0];
            if (lod < 0.5)
                Assert.True(red is 0 or 255, $"({px}, {py}) at level of detail {lod:F2} is {red}, not a level-0 texel");
            else
                Assert.Equal(Srgb(0.5f), red);
            checkedPixels++;
        }

        Assert.InRange(checkedPixels, 1000, size * size);
    }

    private static PixelBuffer Render(Model model, int size = 8)
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        PixelBuffer target = PixelBuffer.Allocate(size, size, PixelFormat.Bgra8);
        renderer.Render(
            prepared,
            new ModelCamera
            {
                Position = Vector3.Zero,
                Target = -Vector3.UnitZ,
                VerticalFieldOfView = MathF.PI / 2,
            },
            target,
            new RenderOptions { Mode = RenderMode.Unlit }
        );
        return target;
    }

    private static Model TexturedQuad(byte[] image, TextureSampler sampler, float uScale = 1, int texCoord = 0)
    {
        Vector2[] uv = [new(0, 1), new(uScale, 1), new(uScale, 0), new(0, 0)];
        var primitive = new MeshPrimitive
        {
            Positions = new[] { new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1) },
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
            TexCoords =
            [
                .. Enumerable
                    .Range(0, texCoord + 1)
                    .Select(set => (ReadOnlyMemory<Vector2>)(set == texCoord ? uv : new Vector2[4])),
            ],
            Material = 0,
        };
        return new Model
        {
            Meshes = [new ModelMesh { Primitives = [primitive] }],
            Nodes = [new ModelNode { Mesh = 0 }],
            Materials = [new ModelMaterial { BaseColorTexture = new TextureSlot(0, texCoord) }],
            Textures = [new ModelTexture(0, sampler)],
            Images = [new ModelImage { MimeType = "image/png", Data = image }],
        };
    }

    private static byte[] Png(int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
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

    private static byte[] Pixel(PixelBuffer target, int x, int y)
    {
        ReadOnlySpan<byte> bgra = target.GetRow(0, y).Slice(x * 4, 4);
        return [bgra[2], bgra[1], bgra[0], bgra[3]];
    }

    private static int Srgb(float linear) => (int)MathF.Round(255 * ((1.055f * MathF.Pow(linear, 1 / 2.4f)) - 0.055f));
}
