using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;
using Xunit;

namespace Darkraise.Imaging.Tests.Viewports;

/// <summary>
/// What a WIDE document puts on the canvas. A 16 bpc document composites at eight bytes per pixel while
/// the frame the canvas uploads is fixed at four (premultiplied BGRA8, <c>FramePool.Resize</c>), so the
/// blit into a frame has to NARROW every channel. At 8 bpc the two widths coincide and a byte-for-byte
/// pixel copy is accidentally correct, which is why every other frame test here — and every on-glass
/// check in this repository — passed over a defect that made a 16 bpc document paint as garbage: they
/// all paint 8 bpc documents. A camera raw is the first 16 bpc document the shipped app routes to a
/// canvas on its own.
/// <para>These assert the frame bytes, not the screen, because the frame is the last place the engine
/// owns: <c>CanvasControl.ApplyFrame</c> hands the buffer to ID2D1Bitmap::CopyFromMemory verbatim.</para>
/// </summary>
public sealed class FrameDepthTests
{
    private const int Size = 64;

    // Four channels distinct from one another AND from their own halves, so a copy that takes the wrong
    // byte of a 16-bit channel, or the right byte of the wrong channel, cannot coincide with the answer.
    // Packed the way BackgroundFill.Color reads it (ColorMapping.Widen8To16): 0xAARRGGBB.
    private const byte ExpectedB = 0x10;
    private const byte ExpectedG = 0x20;
    private const byte ExpectedR = 0x30;
    private const byte ExpectedA = 0xFF;
    private const uint FillBgra = 0xFF302010;

    // 120 s to match RenderDirectorTests.WaitFor, which waits on the same first-frame render under the
    // same load and documents why 30 s is not enough (see that class's WaitFor summary).
    private static async Task<bool> WaitFor(Func<bool> cond, int ms = 120_000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond())
                return true;
            await Task.Delay(10);
        }
        return cond();
    }

    [Theory]
    [InlineData(ColorDepth.Bpc8)]
    [InlineData(ColorDepth.Bpc16)]
    public async Task AFlatDocument_ReachesTheFrameAsItsOwnColour(ColorDepth depth)
    {
        Assert.Equal((ExpectedB, ExpectedG, ExpectedR, ExpectedA), await CentrePixel(depth, FillBgra));
    }

    // The composite is straight alpha and the frame is premultiplied, so a translucent pixel has to be
    // multiplied through on the way in: copied straight, the canvas adds the checkerboard under a colour
    // that already carries its full weight, and a 33% red layer paints brighter than the red itself.
    [Theory]
    [InlineData(ColorDepth.Bpc8)]
    [InlineData(ColorDepth.Bpc16)]
    public async Task ATranslucentDocument_ReachesTheFramePremultiplied(ColorDepth depth)
    {
        Assert.Equal(((byte)0, (byte)0, (byte)0x55, (byte)0x55), await CentrePixel(depth, 0x55FF0000));
    }

    private static async Task<(byte B, byte G, byte R, byte A)> CentrePixel(ColorDepth depth, uint fillBgra)
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(Size, Size),
            72,
            depth,
            ColorProfileId.SRgb,
            BackgroundFill.Color(fillBgra),
            TestContext.Current.CancellationToken
        );

        var gate = new Lock();
        byte[]? latest = null;
        int stride = 0;
        int frames = 0;

        var vp = doc.CreateViewport(
            new ViewportSpec(new RectD(0, 0, Size, Size), 1.0, new SizeI(Size, Size), MonitorProfileId.Default)
        );
        vp.FrameAvailable += f =>
        {
            lock (gate)
            {
                latest = f.PixelsBgra.ToArray();
                stride = f.Stride;
                frames++;
            }
            f.Dispose();
        };
        vp.RequestFullFrame();
        Assert.True(await WaitFor(() => Volatile.Read(ref frames) >= 1));

        byte[] pixels;
        int rowBytes;
        lock (gate)
        {
            pixels = latest!;
            rowBytes = stride;
        }

        // Mid-document, well away from any edge the nearest-neighbour mapping could round off.
        int p = (Size / 2 * rowBytes) + (Size / 2 * 4);
        return (pixels[p], pixels[p + 1], pixels[p + 2], pixels[p + 3]);
    }
}
