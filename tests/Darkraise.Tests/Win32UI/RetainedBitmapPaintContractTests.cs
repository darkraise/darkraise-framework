namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

// FX-01 paint-contract acceptance goldens (Tasks 9-11) for the retained GPU bitmap. Each observes the
// shipped behaviour through the HWND-free software-DC offscreen harness — no Desktop collection, no HWND
// (the suite's guard throws on any window creation). The plan's DesktopWindowHarness/CreateManagerHarness
// don't exist; these drive the same manager + standalone-target seam the existing RetainedBitmap tests use.
[Collection("ThemeManager")]
public class RetainedBitmapPaintContractTests
{
    public RetainedBitmapPaintContractTests() => ThemeManager.Initialize();

    // Opaque red, premultiplied BGRA (B=0, G=0, R=255, A=255).
    private static byte[] OpaqueRed(int w, int h)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i + 2] = 255; // R
            buf[i + 3] = 255; // A
        }
        return buf;
    }

    // (a) A CopyFromMemory performed OUTSIDE any BeginDraw bracket must still be visible when the bitmap
    // is later drawn inside a frame. Teeth: an empty/stale bitmap would draw transparent, so the red
    // assertion (and the alpha check) would fail.
    [Fact]
    public void CopyOutsideBeginDraw_IsVisibleWhenDrawn()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);

        using RetainedBitmap bmp = manager.CreateRetainedBitmap(scope.RenderTarget, 2, 2);
        bmp.CopyFromMemory(OpaqueRed(2, 2), 2 * 4, 0, 0, 2, 2); // resource op, outside any BeginDraw

        D2DOffscreenHarness.Surface surface = scope.Capture(
            ctx =>
                ctx.DrawRetainedBitmap(
                    bmp,
                    dx: 0,
                    dy: 0,
                    dw: 8,
                    dh: 8,
                    sx: 0,
                    sy: 0,
                    sw: 2,
                    sh: 2,
                    BitmapInterpolation.NearestNeighbor
                ),
            manager
        );

        AssertPixel(surface, x: 4, y: 4, b: 0, g: 0, r: 255, a: 255);
    }

    // (b) A partial (1-texel) CopyFromMemory must update only that texel and leave the rest untouched.
    // Fill white, overwrite texel (0,0) with red, blit 2x2 -> 16x16 nearest-neighbor so each texel is an
    // 8x8 block. Teeth: a partial copy that wrongly cleared or overwrote the whole surface would turn the
    // white quadrants red (or transparent), failing the three white assertions.
    [Fact]
    public void PartialCopy_UpdatesOnlyItsRegion()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Surface surface = D2DOffscreenHarness.Render(
            16,
            ctx =>
            {
                using RetainedBitmap bmp = ctx.CreateRetainedBitmap(2, 2);

                var white = new byte[2 * 2 * 4];
                Array.Fill(white, (byte)0xFF);
                bmp.CopyFromMemory(white, 2 * 4, 0, 0, 2, 2);

                bmp.CopyFromMemory(OpaqueRed(1, 1), 1 * 4, 0, 0, 1, 1); // only texel (0,0)

                ctx.DrawRetainedBitmap(
                    bmp,
                    dx: 0,
                    dy: 0,
                    dw: 16,
                    dh: 16,
                    sx: 0,
                    sy: 0,
                    sw: 2,
                    sh: 2,
                    BitmapInterpolation.NearestNeighbor
                );
            },
            manager
        );

        AssertPixel(surface, x: 4, y: 4, b: 0, g: 0, r: 255, a: 255); // TL texel -> red
        AssertPixel(surface, x: 12, y: 4, b: 255, g: 255, r: 255, a: 255); // TR stays white
        AssertPixel(surface, x: 4, y: 12, b: 255, g: 255, r: 255, a: 255); // BL stays white
        AssertPixel(surface, x: 12, y: 12, b: 255, g: 255, r: 255, a: 255); // BR stays white
    }

    // (c) Drawing a retained bitmap must upload nothing — the whole point of "retained" is that the pixels
    // already live GPU-side. Record UploadedByteCount after the one upload, draw three times, assert the
    // count is unchanged. Teeth: if a draw re-uploaded, the count would rise.
    [Fact]
    public void Draw_PerformsZeroUploads()
    {
        long uploadedAfterCopy = 0;
        long uploadedAfterDraws = 0;

        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Render(
            16,
            ctx =>
            {
                using RetainedBitmap bmp = ctx.CreateRetainedBitmap(2, 2);

                var full = new byte[2 * 2 * 4];
                Array.Fill(full, (byte)0xFF);
                bmp.CopyFromMemory(full, 2 * 4, 0, 0, 2, 2);
                uploadedAfterCopy = bmp.UploadedByteCount;

                for (int i = 0; i < 3; i++)
                    ctx.DrawRetainedBitmap(
                        bmp,
                        dx: 0,
                        dy: 0,
                        dw: 16,
                        dh: 16,
                        sx: 0,
                        sy: 0,
                        sw: 2,
                        sh: 2,
                        BitmapInterpolation.NearestNeighbor
                    );

                uploadedAfterDraws = bmp.UploadedByteCount;
            },
            manager
        );

        Assert.Equal(2L * 2 * 4, uploadedAfterCopy); // the single full-rect copy is accounted for
        Assert.Equal(uploadedAfterCopy, uploadedAfterDraws); // the three draws added nothing
    }

    // (d) Device-loss recovery round-trip: after SimulateDeviceLoss the handle's native bitmap is recreated
    // (pointer changes — teeth: a no-op/absent recreate leaves the old pointer, failing the NotEqual), it is
    // flagged content-lost until re-supplied, and once re-uploaded it draws correctly. This does NOT prove
    // recreation targeted rt2 specifically: ID2D1DCRenderTargets from one factory SHARE a resource domain,
    // so an rt1 bitmap draws into rt2 without D2DERR_WRONG_RESOURCE_DOMAIN (verified by neuter), and rt1 is
    // never truly "lost" here — correct-target discrimination against a genuinely dead device is a real-GPU
    // (desktop) concern, ledgered for a D-phase.
    [Fact]
    public void DeviceLoss_RecreatesBitmapHandle_AndReuploadDraws()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var rt1 = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        using var rt2 = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);

        using RetainedBitmap bmp = manager.CreateRetainedBitmap(rt1.RenderTarget, 2, 2);
        IntPtr oldNative = bmp.NativeBitmap;

        manager.SimulateDeviceLoss(rt2.RenderTarget);
        Assert.True(bmp.IsContentLost); // recreated empty; content must be re-supplied
        Assert.NotEqual(oldNative, bmp.NativeBitmap); // native bitmap actually recreated (teeth: no-op leaves it)

        bmp.CopyFromMemory(OpaqueRed(2, 2), 2 * 4, 0, 0, 2, 2);
        Assert.False(bmp.IsContentLost);

        D2DOffscreenHarness.Surface surface = rt2.Capture(
            ctx =>
                ctx.DrawRetainedBitmap(
                    bmp,
                    dx: 0,
                    dy: 0,
                    dw: 8,
                    dh: 8,
                    sx: 0,
                    sy: 0,
                    sw: 2,
                    sh: 2,
                    BitmapInterpolation.NearestNeighbor
                ),
            manager
        );

        AssertPixel(surface, x: 4, y: 4, b: 0, g: 0, r: 255, a: 255);
    }

    private static void AssertPixel(D2DOffscreenHarness.Surface surface, int x, int y, byte b, byte g, byte r, byte a)
    {
        var (pb, pg, pr, pa) = surface.At(x, y);
        Assert.Equal((b, g, r, a), (pb, pg, pr, pa));
    }
}
