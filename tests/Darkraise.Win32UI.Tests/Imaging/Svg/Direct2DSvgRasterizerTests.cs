using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Tests.Svg;

public sealed class Direct2DSvgRasterizerTests : IDisposable
{
    private const string RedSquare = """
        <svg xmlns="http://www.w3.org/2000/svg" width="20" height="10">
          <rect x="10" y="0" width="10" height="10" fill="#ff0000"/>
        </svg>
        """;

    private readonly Direct2DSvgRasterizer _rasterizer =
        Direct2DSvgRasterizer.TryCreate() ?? throw new InvalidOperationException("Direct2D has no SVG renderer on this host.");

    public void Dispose() => _rasterizer.Dispose();

    [Fact]
    public void TheWholeDocument_IsDrawnAtTheRequestedScale_TransparentWhereNothingIsDrawn()
    {
        using PixelBuffer pixels = Rasterize(RedSquare, new SvgRasterRequest(new RectD(0, 0, 20, 10), 40, 20));

        Assert.Equal((40, 20), (pixels.Width, pixels.Height));
        Assert.Equal(SvgDocument.PixelFormat, pixels.Format);
        Assert.Equal([0, 0, 0, 0], Pixel(pixels, 10, 10));
        Assert.Equal([0, 0, 255, 255], Pixel(pixels, 30, 10));
        Assert.Equal([0, 0, 0, 0], Pixel(pixels, 19, 10));
        Assert.Equal([0, 0, 255, 255], Pixel(pixels, 21, 10));
    }

    // A view disposes its rasterizer while its page's drawings are still queued or running on the thread pool.
    [Fact]
    public async Task Dispose_WhileDrawing_LetsTheDrawingsFinish_AndRefusesNewOnes()
    {
        byte[] document = Encoding.UTF8.GetBytes(RedSquare);
        SvgDocumentInfo info = SvgDocument.Read(document);
        using var started = new CountdownEvent(4);
        Task[] drawings =
        [
            .. Enumerable
                .Range(0, 4)
                .Select(_ =>
                    Task.Run(() =>
                    {
                        _rasterizer.Rasterize(document, info, SvgRasterRequest.Whole(info, 512)).Dispose();
                        started.Signal();
                        while (true)
                            _rasterizer.Rasterize(document, info, SvgRasterRequest.Whole(info, 512)).Dispose();
                    })
                ),
        ];
        Assert.True(started.Wait(TimeSpan.FromSeconds(30)));

        _rasterizer.Dispose();

        foreach (Task drawing in drawings)
            await Assert.ThrowsAsync<ObjectDisposedException>(() => drawing.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    // Direct2D reads and draws a document's elements inside each other, here on the stack a Windows program's threads have.
    [Fact]
    public void ADocumentAsDeepAsAPageMayNest_IsDrawn()
    {
        string svg =
            "<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'>"
            + string.Concat(Enumerable.Repeat("<g opacity='0.999'>", 254))
            + "<rect width='4' height='4' fill='#ff0000'/>"
            + string.Concat(Enumerable.Repeat("</g>", 254))
            + "</svg>";
        byte[]? pixel = null;
        var thread = new Thread(
            () =>
            {
                using PixelBuffer pixels = Rasterize(svg, new SvgRasterRequest(new RectD(0, 0, 4, 4), 4, 4));
                pixel = Pixel(pixels, 2, 2);
            },
            1536 * 1024
        );
        thread.Start();
        thread.Join();

        Assert.True(pixel is [0, 0, > 0, > 0], string.Join(' ', pixel ?? []));
    }

    [Fact]
    public void ARegion_IsDrawnAlone_FillingTheResult()
    {
        using PixelBuffer pixels = Rasterize(RedSquare, new SvgRasterRequest(new RectD(5, 0, 10, 10), 100, 100));

        Assert.Equal([0, 0, 0, 0], Pixel(pixels, 45, 50));
        Assert.Equal([0, 0, 255, 255], Pixel(pixels, 55, 50));
    }

    [Fact]
    public void TextAndFilters_AreUnsupported_AndTheRestIsStillDrawn()
    {
        const string Svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="10" height="10">
              <defs><filter id="f"><feGaussianBlur stdDeviation="2"/></filter></defs>
              <rect width="10" height="10" fill="#0000ff"/>
              <text x="0" y="8">Hi</text>
            </svg>
            """;
        SvgDocumentInfo info = SvgDocument.Read(Encoding.UTF8.GetBytes(Svg));

        using PixelBuffer pixels = Rasterize(Svg, SvgRasterRequest.Whole(info, 64));

        Assert.Equal(["filter", "feGaussianBlur", "text"], info.UnsupportedBy(_rasterizer));
        Assert.Equal([255, 0, 0, 255], Pixel(pixels, 5, 5));
    }

    [Fact]
    public void AbsoluteUnits_DrawAtTheIntrinsicSize()
    {
        const string Svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="1in" height="0.5in" viewBox="0 0 2 1">
              <rect x="1" width="1" height="1" fill="#00ff00"/>
            </svg>
            """;
        SvgDocumentInfo info = SvgDocument.Read(Encoding.UTF8.GetBytes(Svg));

        using PixelBuffer pixels = Rasterize(Svg, SvgRasterRequest.Whole(info, 1000));

        Assert.Equal((96, 48), (pixels.Width, pixels.Height));
        Assert.Equal([0, 0, 0, 0], Pixel(pixels, 24, 24));
        Assert.Equal([0, 255, 0, 255], Pixel(pixels, 72, 24));
    }

    [Fact]
    public void ADocumentDirect2DCannotRead_FailsAsMalformed()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"4\" height=\"4\"><rect width=\"4\""
        );
        var info = new SvgDocumentInfo(4, 4, null, ["svg"]);

        Assert.Throws<MalformedFileException>(() => _rasterizer.Rasterize(bytes, info, SvgRasterRequest.Whole(info, 4)));
    }

    [Fact]
    public async Task Renders_RunConcurrently()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(RedSquare);
        SvgDocumentInfo info = SvgDocument.Read(bytes);

        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(_ =>
                    Task.Run(() =>
                    {
                        using PixelBuffer pixels = _rasterizer.Rasterize(bytes, info, SvgRasterRequest.Whole(info, 20));
                        Assert.Equal([0, 0, 255, 255], Pixel(pixels, 15, 5));
                    })
                )
        );
    }

    private PixelBuffer Rasterize(string svg, SvgRasterRequest request)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(svg);
        return _rasterizer.Rasterize(bytes, SvgDocument.Read(bytes), request);
    }

    private static byte[] Pixel(PixelBuffer pixels, int x, int y) => pixels.GetRow(0, y).Slice(x * 4, 4).ToArray();
}
