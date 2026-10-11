using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;
using Xunit;

namespace Darkraise.Imaging.Tests.Viewports;

/// <summary>
/// A published frame has to define every pixel of the region it declares dirty, including the pixels
/// that fall outside the document. The frame pool only zeroes a buffer when it is resized, so a buffer
/// reused at a new pan offset still holds the previous view's picture wherever the new view does not
/// cover it — which the canvas then blits to the screen as a smear behind the moving image.
/// </summary>
public sealed class FrameLetterboxTests
{
    private const int Output = 256;
    private const int Doc = 64;

    private static async Task<bool> WaitFor(Func<bool> cond, int ms = 30000)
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

    [Fact]
    public async Task PanningAcrossASmallDocument_LeavesNoPreviousFramePixelsOutsideIt()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(Doc, Doc),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );

        var gate = new Lock();
        byte[]? latest = null;
        int stride = 0;
        int frames = 0;

        // The document is a quarter of the viewport's width, so most output pixels map outside it and
        // must stay transparent for the canvas's checkerboard to show through.
        var vp = doc.CreateViewport(Spec(0));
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

        // Pan the document across the viewport. Every offset is a fresh full frame, and each one cycles
        // another pool buffer, so by the end every buffer has held the picture at some earlier place.
        for (int x = 16; x <= 128; x += 16)
        {
            int before = Volatile.Read(ref frames);
            vp.Update(Spec(-x));
            await WaitFor(() => Volatile.Read(ref frames) > before);
        }

        int settled = Volatile.Read(ref frames);
        await WaitFor(() => false, 500); // let any in-flight refine land, so the last frame is the final one
        Assert.True(Volatile.Read(ref frames) >= settled);

        byte[] pixels;
        int rowBytes;
        lock (gate)
        {
            pixels = latest!;
            rowBytes = stride;
        }

        // The document now sits at output x in [128, 192). Sample well to its left, where it used to be.
        int alpha = pixels[(32 * rowBytes) + (32 * 4) + 3];
        Assert.Equal(0, alpha);
    }

    private static ViewportSpec Spec(double originX) =>
        new(new RectD(originX, 0, Output, Output), 1.0, new SizeI(Output, Output), MonitorProfileId.Default);
}
