using System.Text;
using Darkraise.Assets;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;

namespace Darkraise.Tests.Assets;

public sealed class SvgPreviewProviderTests : IDisposable
{
    private readonly AssetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("a.svg", true)]
    [InlineData("a.SVG", true)]
    [InlineData("a.png", false)]
    [InlineData("a.svgz", false)]
    public void CanPreview_SvgFilesOnly(string name, bool expected)
    {
        var entry = new AssetEntry(name, name, AssetKind.Image, 0, default);

        Assert.Equal(expected, new SvgPreviewProvider().CanPreview(entry));
    }

    [Fact]
    public void TheImageProvider_LeavesSvgFilesToThisOne()
    {
        var entry = new AssetEntry("a.svg", "a.svg", AssetKind.Image, 0, default);

        Assert.False(new ImagePreviewProvider(CodecRegistry.CreateDefault()).CanPreview(entry));
    }

    [Fact]
    public void WithoutARasterizer_TheFrameworksOwnDraws()
    {
        AssetEntry entry = WriteSvg(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"4\" height=\"2\"><rect width=\"4\" height=\"2\" fill=\"red\"/></svg>"
        );

        using PixelBuffer preview = new SvgPreviewProvider().CreatePreview(entry, 64);

        Assert.Equal((64, 32), (preview.Width, preview.Height));
        Assert.Equal<byte>([0, 0, 255, 255], preview.GetRow(0, 16).Slice(32 * 4, 4).ToArray());
    }

    [Fact]
    public void APreview_AsksForTheWholeDocument_FittedToTheSize()
    {
        AssetEntry entry = WriteSvg("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"400\" height=\"200\"><rect/></svg>");
        var rasterizer = new RecordingRasterizer();

        using PixelBuffer pixels = new SvgPreviewProvider(rasterizer).CreatePreview(entry, 64);

        Assert.Equal(new SvgRasterRequest(new RectD(0, 0, 400, 200), 64, 32), rasterizer.Request);
        Assert.Equal(["svg", "rect"], rasterizer.Info!.ElementNames);
        Assert.Equal((64, 32), (pixels.Width, pixels.Height));
    }

    // svg UI-2: a vector is drawn at the thumbnail's size, never enlarged from its own few pixels.
    [Fact]
    public void ASmallDocument_IsDrawnAtTheThumbnailSize()
    {
        AssetEntry entry = WriteSvg("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"8\"><rect/></svg>");
        var rasterizer = new RecordingRasterizer();

        using PixelBuffer pixels = new SvgPreviewProvider(rasterizer).CreatePreview(entry, 128);

        Assert.Equal(new SvgRasterRequest(new RectD(0, 0, 16, 8), 128, 64), rasterizer.Request);
        Assert.Equal((128, 64), (pixels.Width, pixels.Height));
    }

    [Fact]
    public void AMalformedDocument_FailsBeforeTheRasterizer()
    {
        AssetEntry entry = WriteSvg("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect>");
        var rasterizer = new RecordingRasterizer();

        Assert.Throws<MalformedFileException>(() => new SvgPreviewProvider(rasterizer).CreatePreview(entry, 64));
        Assert.Null(rasterizer.Info);
    }

    private AssetEntry WriteSvg(string text) => _folder.Write("a.svg", Encoding.UTF8.GetBytes(text), AssetKind.Image);

    private sealed class RecordingRasterizer : ISvgRasterizer
    {
        public SvgDocumentInfo? Info { get; private set; }

        public SvgRasterRequest Request { get; private set; }

        public IReadOnlySet<string> SupportedElements { get; } = new HashSet<string>(["svg"]);

        public PixelBuffer Rasterize(
            ReadOnlyMemory<byte> document,
            SvgDocumentInfo info,
            SvgRasterRequest request,
            CancellationToken cancellationToken = default
        )
        {
            (Info, Request) = (info, request);
            return PixelBuffer.Allocate(request.Width, request.Height, SvgDocument.PixelFormat);
        }
    }
}
