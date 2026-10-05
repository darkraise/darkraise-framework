using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Viewports;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Viewports;

// FR-SEL-08's overlay (doc 04 §Quick Mask, v0.34 D98): drawn over the frame after the composite, weighted
// by how unselected each pixel is. The byte expectations follow QuickMaskOverlay's formula, worked by hand
// for a 50% red overlay over mid-grey (128): m = 0 gives a = 128, m = 128 gives a = 64.
public sealed class QuickMaskOverlayTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static ViewportSpec OneToOne(int width, int height) =>
        new(
            new RectD(0, 0, width, height),
            1.0,
            new SizeI(width, height),
            MonitorProfileId.Default
        );

    private static byte[] Frame(int width, int height, byte b, byte g, byte r, byte a)
    {
        var buffer = new byte[width * height * 4];
        for (int i = 0; i < buffer.Length; i += 4)
        {
            buffer[i] = b;
            buffer[i + 1] = g;
            buffer[i + 2] = r;
            buffer[i + 3] = a;
        }
        return buffer;
    }

    private static (byte, byte, byte, byte) Pixel(byte[] buffer, int stride, int x, int y)
    {
        int p = (y * stride) + (x * 4);
        return (buffer[p], buffer[p + 1], buffer[p + 2], buffer[p + 3]);
    }

    private static QuickMaskState Uniform(SizeI size, byte value) =>
        new(MaskSurface.CreateUniform(size, value), Red, 0.5f);

    [Theory]
    [InlineData(0, 64, 64, 192, 255)]
    [InlineData(128, 96, 96, 160, 255)]
    [InlineData(255, 128, 128, 128, 255)]
    public void OverAnOpaqueGrey_TheOverlayFollowsTheMask(byte m, byte b, byte g, byte r, byte a)
    {
        var size = new SizeI(4, 4);
        var buffer = Frame(4, 4, 128, 128, 128, 255);

        QuickMaskOverlay.Blend(
            Uniform(size, m),
            size,
            OneToOne(4, 4),
            buffer,
            16,
            new RectI(0, 0, 4, 4),
            Ct
        );

        Assert.Equal((b, g, r, a), Pixel(buffer, 16, 1, 1));
    }

    [Fact]
    public void OverATransparentPixel_TheOverlayIsPremultiplied()
    {
        var size = new SizeI(4, 4);
        var buffer = Frame(4, 4, 0, 0, 0, 0);

        QuickMaskOverlay.Blend(
            Uniform(size, 0),
            size,
            OneToOne(4, 4),
            buffer,
            16,
            new RectI(0, 0, 4, 4),
            Ct
        );

        Assert.Equal(((byte)0, (byte)0, (byte)128, (byte)128), Pixel(buffer, 16, 2, 2));
    }

    [Fact]
    public void OutsideTheCanvas_NothingIsTouched()
    {
        var canvas = new SizeI(4, 4);
        var buffer = Frame(8, 4, 10, 20, 30, 40);

        QuickMaskOverlay.Blend(
            Uniform(canvas, 0),
            canvas,
            OneToOne(8, 4),
            buffer,
            32,
            new RectI(0, 0, 8, 4),
            Ct
        );

        Assert.Equal(((byte)10, (byte)20, (byte)30, (byte)40), Pixel(buffer, 32, 6, 1));
        Assert.NotEqual(((byte)10, (byte)20, (byte)30, (byte)40), Pixel(buffer, 32, 1, 1));
    }

    [Fact]
    public async Task AZoomedOutFrame_SamplesTheMaskAtFullResolution()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var selected = await doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(new RectD(0, 0, 256, 256)),
                SelectionCombineMode.Replace
            ),
            null,
            Ct
        );
        Assert.True(selected.Succeeded);
        var quickMask = new QuickMaskState(doc.CurrentRevision.Selection.Active.Mask, Red, 0.5f);
        var spec = new ViewportSpec(
            new RectD(0, 0, 512, 256),
            0.5,
            new SizeI(256, 128),
            MonitorProfileId.Default
        );
        var buffer = Frame(256, 128, 128, 128, 128, 255);

        QuickMaskOverlay.Blend(
            quickMask,
            new SizeI(512, 256),
            spec,
            buffer,
            1024,
            new RectI(0, 0, 256, 128),
            Ct
        );

        Assert.Equal(((byte)128, (byte)128, (byte)128, (byte)255), Pixel(buffer, 1024, 100, 50));
        Assert.Equal(((byte)64, (byte)64, (byte)192, (byte)255), Pixel(buffer, 1024, 200, 50));
    }

    // 120 s, matching RenderDirectorTests.WaitFor: a first-frame render under the suite's load needs it.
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

    private static async Task<(byte[] Pixels, int Stride)> FirstFrame(Document doc, int size)
    {
        var gate = new Lock();
        byte[]? latest = null;
        int stride = 0;
        using var vp = doc.CreateViewport(
            new ViewportSpec(
                new RectD(0, 0, size, size),
                1.0,
                new SizeI(size, size),
                MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += f =>
        {
            lock (gate)
            {
                latest = f.PixelsBgra.ToArray();
                stride = f.Stride;
            }
            f.Dispose();
        };
        Assert.True(
            await WaitFor(() =>
            {
                lock (gate)
                    return latest is not null;
            })
        );
        lock (gate)
            return (latest!, stride);
    }

    private static async Task<Document> GreyDocInQuickMask(EngineRuntime engine)
    {
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Color(0xFF808080),
            Ct
        );
        var selected = await doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(new RectD(0, 0, 32, 64)),
                SelectionCombineMode.Replace
            ),
            null,
            Ct
        );
        Assert.True(selected.Succeeded);
        Assert.True(
            (await doc.ExecuteAsync(new EnterQuickMaskCommand(Red, 0.5f), null, Ct)).Succeeded
        );
        return doc;
    }

    [Fact]
    public async Task AFrameInQuickMask_ShowsTheOverlayOutsideTheSelection()
    {
        await using var engine = NewEngine();
        var doc = await GreyDocInQuickMask(engine);

        var (pixels, stride) = await FirstFrame(doc, 64);

        Assert.Equal(((byte)128, (byte)128, (byte)128, (byte)255), Pixel(pixels, stride, 16, 32));
        Assert.Equal(((byte)64, (byte)64, (byte)192, (byte)255), Pixel(pixels, stride, 48, 32));
    }

    [Fact]
    public async Task InDevelop_TheOverlayIsNotDrawn()
    {
        await using var engine = NewEngine();
        var doc = await GreyDocInQuickMask(engine);
        await using var develop = await doc.BeginDevelopAsync(Ct);

        var (pixels, stride) = await FirstFrame(doc, 64);

        var (b, g, r, _) = Pixel(pixels, stride, 48, 32);
        Assert.True(
            Math.Abs(r - g) <= 2 && Math.Abs(r - b) <= 2,
            $"Develop showed a tint: B{b} G{g} R{r}"
        );
    }
}
