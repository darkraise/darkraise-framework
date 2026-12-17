namespace Darkraise.Win32UI.Tests;

using System.Diagnostics;
using System.Reflection;
using Darkraise.Assets;
using Darkraise.Imaging.Pixels;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.ThumbnailGridTestSupport;

/// <summary>
/// R18 (asset-grid OP-3, UX-10): the fixed scroll scene over 150,000 items, rasterised. Each frame is a whole Direct2D
/// draw into a software render target, from BeginDraw to an EndDraw that has finished every pixel, through one drawing
/// context held across the frames as a window holds its own (so a thumbnail uploads once). A software target is the
/// slower of the two Direct2D paths, so a median within the budget here is within it on a window's hardware target.
/// </summary>
[Collection("ThemeManager")]
public sealed class ThumbnailGridFrameTimeTests : IDisposable
{
    private const int Width = 1280;
    private const int Height = 800;
    private const int Thumbnail = 128;

    private readonly ThumbnailGridClock _clock = new();

    public ThumbnailGridFrameTimeTests() => ThemeManager.Initialize();

    public void Dispose() => _clock.Dispose();

    [Fact]
    public void PaintingAScrollScene_ThroughDirect2D_Over150000Items_TakesAMedianOf16MillisecondsOrLess()
    {
        Assert.SkipWhen(
            typeof(ThumbnailGrid).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The 16 ms budget is measured in Release: run tools/test.sh --project win32ui -c Release PaintingAScrollScene"
        );
        var grid = MakeGrid(150_000, width: Width, height: Height, size: Thumbnail, mode: ListSelectionMode.Multiple);
        grid.ThumbnailLoader = (index, size, _) => Task.FromResult(new ThumbnailResult { Pixels = Opaque(size, index) });
        grid.SelectAll();

        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var surface = D2DOffscreenHarness.CreateStandaloneRenderTarget(Width);
        using var ctx = new Direct2DDrawingContext(surface.RenderTarget, deviceContext: null, manager);
        var box = new Rectangle(0, 0, Width, Height);

        double Frame()
        {
            long start = Stopwatch.GetTimestamp();
            surface.RenderTarget.BeginDraw();
            ctx.BeginFrame();
            surface.RenderTarget.Clear(IntPtr.Zero);
            grid.PaintContentForTest(ctx, box);
            int hr = surface.RenderTarget.EndDraw(out _, out _);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.True(hr == 0, $"EndDraw hr=0x{hr:X8}");
            return ms;
        }

        for (int warmUp = 0; warmUp < 20; warmUp++)
        {
            _clock.Advance(16);
            Frame();
        }

        // 300 frames of a slow scroll, where every new row gets to load, then 300 of a scrollbar drag through the list.
        var times = new List<double>();
        for (int frame = 0; frame < 600; frame++)
        {
            grid.SnapScrollForTest(frame < 300 ? frame * 40 : 12_000 + (frame - 300) * 8_000);
            _clock.Advance(16);
            times.Add(Frame());
        }

        // The scene drew what it timed: the middle of an item on screen is its opaque thumbnail.
        grid.SnapScrollForTest(0);
        _clock.Advance(16);
        Frame();
        Rectangle item = grid.ItemRectForTest(0);
        var shot = surface.Capture(c => grid.PaintContentForTest(c, box), manager);
        Assert.Equal(255, shot.At(item.X + item.Width / 2, item.Y + Thumbnail / 2).A);

        times.Sort();
        double median = times[times.Count / 2];
        // DARKRAISE_BUDGETS_OUT names the file the asset viewer's scripts/budgets.ps1 reads the measured median from.
        if (Environment.GetEnvironmentVariable("DARKRAISE_BUDGETS_OUT") is { Length: > 0 } budgets)
            File.AppendAllText(
                budgets,
                FormattableString.Invariant(
                    $"r18-median-ms\t{median:F2}\nr18-p95-ms\t{times[times.Count * 95 / 100]:F2}\nr18-worst-ms\t{times[^1]:F2}\n"
                )
            );
        Assert.True(
            median <= 16,
            $"median {median:F2} ms, 95th percentile {times[times.Count * 95 / 100]:F2} ms, worst {times[^1]:F2} ms"
        );
    }

    // An opaque thumbnail of a colour per item, so every well is a real bitmap draw over the tile, not a skipped blank.
    private static PixelBuffer Opaque(int size, int index)
    {
        PixelBuffer pixels = Pixels(size, size);
        Span<byte> plane = pixels.GetPlane(0).Span;
        for (int i = 0; i < plane.Length; i += 4)
        {
            plane[i] = (byte)(index * 37);
            plane[i + 1] = (byte)(index * 11 + i / 4);
            plane[i + 2] = (byte)(index * 5);
            plane[i + 3] = 255;
        }

        return pixels;
    }
}
