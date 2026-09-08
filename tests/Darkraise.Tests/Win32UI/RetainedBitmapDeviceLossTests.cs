namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

// The plan's harness (DesktopWindowHarness.CreateManagerHarness) and its [Collection("Desktop")] don't
// exist: D2DRenderTargetManager only builds its render target from a real HWND (Create() calls
// CreateHwndRenderTarget), and the suite's HwndGuard throws on any NativeWindow.CreateHandle, so no
// manager here can ever reach a live HWND-bound RenderTarget. Instead this drives recreation through
// D2DOffscreenHarness.CreateStandaloneRenderTarget — two distinct HWND-free software DC render targets,
// mirroring the "old device is gone, a new one replaces it" shape of real device loss, passed explicitly
// to SimulateDeviceLoss rather than through the HWND-bound Create() path.
[Collection("ThemeManager")]
public class RetainedBitmapDeviceLossTests
{
    public RetainedBitmapDeviceLossTests() => ThemeManager.Initialize();

    [Fact]
    public void AllocationPrunesDisposedRegistrationsWithoutDeviceLoss()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var target = D2DOffscreenHarness.CreateStandaloneRenderTarget(32);
        using var retained = manager.CreateRetainedBitmap(target.RenderTarget, 2, 2);
        var disposed = new List<RetainedBitmap>();
        for (int index = 0; index < 1000; index++)
        {
            var bitmap = manager.CreateRetainedBitmap(target.RenderTarget, 2, 2);
            bitmap.Dispose();
            disposed.Add(bitmap);
        }
        using var current = manager.CreateRetainedBitmap(target.RenderTarget, 2, 2);
        Assert.Equal(2, manager.LiveRetainedBitmapCount);
        Assert.NotEqual(IntPtr.Zero, retained.NativeBitmap);
        Assert.NotEqual(IntPtr.Zero, current.NativeBitmap);
        GC.KeepAlive(disposed);
    }

    [Fact]
    public void DeviceLoss_FiresContentLost_AndHandleSurvives()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var rt1 = D2DOffscreenHarness.CreateStandaloneRenderTarget(128);
        using var rt2 = D2DOffscreenHarness.CreateStandaloneRenderTarget(128);

        using RetainedBitmap bmp = manager.CreateRetainedBitmap(rt1.RenderTarget, 32, 32);
        int contentLostRaised = 0;
        bmp.ContentLost += () => contentLostRaised++;
        IntPtr oldNative = bmp.NativeBitmap;

        manager.SimulateDeviceLoss(rt2.RenderTarget);

        Assert.Equal(1, contentLostRaised);
        Assert.True(bmp.IsContentLost);
        // Discrimination proof: a no-op recreate leaves the old (or zero) pointer — this fails then.
        Assert.NotEqual(IntPtr.Zero, bmp.NativeBitmap);
        Assert.NotEqual(oldNative, bmp.NativeBitmap); // handle object survived; native pointer recreated
    }

    [Fact]
    public void DeviceLossCallbackCanReplaceOtherImagesWithoutRepeatingNotifications()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var original = D2DOffscreenHarness.CreateStandaloneRenderTarget(32);
        using var replacement = D2DOffscreenHarness.CreateStandaloneRenderTarget(32);
        using var first = manager.CreateRetainedBitmap(original.RenderTarget, 2, 2);
        using var last = manager.CreateRetainedBitmap(original.RenderTarget, 2, 2);
        int losses = 0;
        last.ContentLost += () =>
        {
            losses++;
            first.Dispose();
            using var transient = manager.CreateRetainedBitmap(replacement.RenderTarget, 2, 2);
        };
        manager.SimulateDeviceLoss(replacement.RenderTarget);
        Assert.Equal(1, losses);
        Assert.NotEqual(IntPtr.Zero, last.NativeBitmap);
    }

    [Fact]
    public void FullRectCopyAfterLoss_ClearsContentLost()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var rt1 = D2DOffscreenHarness.CreateStandaloneRenderTarget(128);
        using var rt2 = D2DOffscreenHarness.CreateStandaloneRenderTarget(128);

        using RetainedBitmap bmp = manager.CreateRetainedBitmap(rt1.RenderTarget, 4, 4);
        manager.SimulateDeviceLoss(rt2.RenderTarget);
        Assert.True(bmp.IsContentLost);

        var full = new byte[4 * 4 * 4];
        Array.Fill(full, (byte)0xFF);
        bmp.CopyFromMemory(full, 4 * 4, 0, 0, 4, 4);

        Assert.False(bmp.IsContentLost);
    }

    // Fix 1 (Part 1 review): RetainedBitmap has no back-reference to the manager, so its Dispose() can't
    // remove its own registry entry — a disposed-but-still-rooted handle (the caller kept the local
    // variable) still resolves via TryGetTarget on the next device-loss walk. A naive recreate loop would
    // allocate a FRESH native ID2D1Bitmap and hand it to the disposed handle (whose Dispose already ran
    // and will never release it) — a leak, plus mutating an object the caller already discarded. Proves
    // the loop instead treats NativeBitmap == IntPtr.Zero as the disposed marker: skip before allocating,
    // and prune the entry from the registry.
    [Fact]
    public void DeviceLoss_SkipsAndPrunesDisposedHandle()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var rt1 = D2DOffscreenHarness.CreateStandaloneRenderTarget(128);
        using var rt2 = D2DOffscreenHarness.CreateStandaloneRenderTarget(128);

        RetainedBitmap disposedBmp = manager.CreateRetainedBitmap(rt1.RenderTarget, 8, 8);
        using RetainedBitmap liveBmp = manager.CreateRetainedBitmap(rt1.RenderTarget, 8, 8);
        Assert.Equal(2, manager.LiveRetainedBitmapCount);

        disposedBmp.Dispose();

        manager.SimulateDeviceLoss(rt2.RenderTarget);

        Assert.Equal(IntPtr.Zero, disposedBmp.NativeBitmap); // not resurrected
        Assert.Equal(1, manager.LiveRetainedBitmapCount); // disposed handle pruned; live one remains
        Assert.NotEqual(IntPtr.Zero, liveBmp.NativeBitmap);
    }
}
