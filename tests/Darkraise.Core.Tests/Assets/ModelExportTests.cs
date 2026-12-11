using System.Numerics;
using Darkraise.Assets;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Assets;

public sealed class ModelExportTests : IDisposable
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF, 4, 5, 6];
    private readonly AssetFolder _folder = new();
    private readonly SoftwareRenderer _renderer = new();

    public void Dispose() => _folder.Dispose();

    // The view's opaque background and grid are dropped; the edges are anti-aliased, as at rest quality.
    [Fact]
    public void RenderView_DrawsTheCameraAtTheChosenSize_OnATransparentBackground_Supersampled()
    {
        using IPreparedModel prepared = _renderer.Prepare(Square());
        ModelCamera camera = ModelCamera.Frame(prepared.Bounds, aspect: 2);
        var view = new RenderOptions { Background = new RenderColor(10, 20, 30, 255), Grid = FloorGrid.For(prepared.Bounds) };

        using PixelBuffer image = ModelExport.RenderView(_renderer, prepared, camera, view, 60, 30);

        Assert.Equal((60, 30, PixelFormat.Bgra8), (image.Width, image.Height, image.Format));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(image, 0, 0));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(image, 59, 29));
        Assert.Equal(255, Pixel(image, 30, 15)[3]);
        Assert.Contains(Enumerable.Range(0, 60), x => Pixel(image, x, 15)[3] is > 0 and < 255);
    }

    [Fact]
    public void RenderView_KeepsTheViewsMode()
    {
        using IPreparedModel prepared = _renderer.Prepare(Square());
        ModelCamera camera = ModelCamera.Frame(prepared.Bounds, aspect: 1);

        using PixelBuffer image = ModelExport.RenderView(
            _renderer,
            prepared,
            camera,
            new RenderOptions { Mode = RenderMode.Normals },
            20,
            20
        );

        Assert.Equal(new byte[] { 255, 128, 128, 255 }, Pixel(image, 10, 10));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 8193)]
    public void RenderView_RefusesASizeOutsideOneTo8192(int width, int height)
    {
        using IPreparedModel prepared = _renderer.Prepare(Square());

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ModelExport.RenderView(_renderer, prepared, ModelCamera.Frame(prepared.Bounds, 1), new RenderOptions(), width, height)
        );
    }

    [Fact]
    public void WriteViewPng_WritesThePictureWithItsAlpha()
    {
        using IPreparedModel prepared = _renderer.Prepare(Square());
        string target = _folder.PathOf("out/view.png");

        ModelExport.WriteViewPng(
            CodecRegistry.CreateDefault(),
            _renderer,
            prepared,
            ModelCamera.Frame(prepared.Bounds, 1),
            new RenderOptions(),
            24,
            16,
            target
        );

        using IByteSource source = ByteSource.FromFile(target);
        using PixelBuffer decoded = CodecRegistry.CreateDefault().DecodeToBuffer(source, target: PixelFormat.Bgra8);
        Assert.Equal((24, 16), (decoded.Width, decoded.Height));
        Assert.Equal(0, Pixel(decoded, 0, 0)[3]);
        Assert.Equal(255, Pixel(decoded, 12, 8)[3]);
        Assert.False(File.Exists(target + ".partial"));
    }

    [Fact]
    public void EmbeddedTextures_AreTheImagesTheFileHolds_NamedByImageOrModel()
    {
        var model = new Model
        {
            Images =
            [
                new ModelImage
                {
                    Name = "albedo",
                    MimeType = "image/png",
                    Data = PngSignature,
                },
                new ModelImage
                {
                    Name = "outside",
                    MimeType = "image/png",
                    Uri = "outside.png",
                    Data = PngSignature,
                },
                new ModelImage { MimeType = "image/jpeg", Data = JpegSignature },
                new ModelImage { Name = "missing", MimeType = "image/png" },
                new ModelImage { Name = "rough.png", Data = PngSignature },
                new ModelImage
                {
                    Name = "a/b:c",
                    MimeType = "image/jpeg",
                    Data = JpegSignature,
                },
            ],
        };

        IReadOnlyList<EmbeddedTexture> textures = ModelExport.EmbeddedTextures(model, "crate");

        Assert.Equal([new(0, "albedo.png"), new(2, "crate-2.jpg"), new(4, "rough.png"), new(5, "a_b_c.jpg")], textures);
    }

    [Fact]
    public void EmbeddedTextures_NumberRepeatedNames()
    {
        var model = new Model
        {
            Images =
            [
                new ModelImage
                {
                    Name = "skin",
                    MimeType = "image/png",
                    Data = PngSignature,
                },
                new ModelImage
                {
                    Name = "Skin",
                    MimeType = "image/png",
                    Data = PngSignature,
                },
                new ModelImage
                {
                    Name = "skin",
                    MimeType = "image/png",
                    Data = PngSignature,
                },
            ],
        };

        Assert.Equal(
            ["skin.png", "Skin (2).png", "skin (3).png"],
            ModelExport.EmbeddedTextures(model, "m").Select(texture => texture.FileName)
        );
    }

    [Fact]
    public void WriteTextures_WritesEachTexturesBytesUnchanged()
    {
        var model = new Model
        {
            Images =
            [
                new ModelImage
                {
                    Name = "a",
                    MimeType = "image/png",
                    Data = PngSignature,
                },
                new ModelImage
                {
                    Name = "b",
                    MimeType = "image/jpeg",
                    Data = JpegSignature,
                },
            ],
        };
        string folder = _folder.PathOf("textures");

        int written = ModelExport.WriteTextures(model, ModelExport.EmbeddedTextures(model, "m"), folder);

        Assert.Equal(2, written);
        Assert.Equal(PngSignature, File.ReadAllBytes(Path.Combine(folder, "a.png")));
        Assert.Equal(JpegSignature, File.ReadAllBytes(Path.Combine(folder, "b.jpg")));
    }

    [Fact]
    public void WriteGlb_ReplacesTheTarget_LeavingNoPartialFile()
    {
        string target = _folder.PathOf("out/square.glb");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, [1, 2, 3]);

        ModelExport.WriteGlb(Square(), target);

        Model back = ModelReaderRegistry.CreateDefault().ReadFile(target);
        Assert.Equal(Square().Meshes[0].Primitives[0].Positions.ToArray(), back.Meshes[0].Primitives[0].Positions.ToArray());
        Assert.False(File.Exists(target + ".partial"));
    }

    [Fact]
    public void WriteGlb_ThatFails_LeavesTheTargetAsItWas_AndNoPartialFile()
    {
        string target = _folder.PathOf("square.glb");
        File.WriteAllBytes(target, [1, 2, 3]);
        var model = new Model
        {
            Meshes =
            [
                new ModelMesh
                {
                    Primitives = [new MeshPrimitive { Positions = new[] { Vector3.Zero }, Indices = new uint[] { 0, 0, 1 } }],
                },
            ],
            Nodes = [new ModelNode { Mesh = 0 }],
        };

        Assert.Throws<ArgumentException>(() => ModelExport.WriteGlb(model, target));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(target));
        Assert.False(File.Exists(target + ".partial"));
    }

    private static Model Square() =>
        new()
        {
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = new[]
                            {
                                new Vector3(0, 0, 0),
                                new Vector3(1, 0, 0),
                                new Vector3(1, 1, 0),
                                new Vector3(0, 1, 0),
                            },
                            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
                        },
                    ],
                },
            ],
            Nodes = [new ModelNode { Mesh = 0 }],
        };

    private static byte[] Pixel(PixelBuffer buffer, int x, int y) => buffer.GetRow(0, y).Slice(x * 4, 4).ToArray();
}
