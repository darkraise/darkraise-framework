namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

public class RetainedBitmapDomainGuardTests
{
    [Fact]
    public void AContextMayDrawABitmapItsOwnManagerAllocated()
    {
        var manager = new D2DRenderTargetManager(IntPtr.Zero);
        bool? permitted = null;

        D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                using var bitmap = ctx.CreateRetainedBitmap(16, 16);
                permitted = ctx.CanDrawRetainedBitmap(bitmap);
            },
            renderTargetManager: manager
        );

        Assert.True(permitted);
    }

    [Fact]
    public void AContextMayNotDrawABitmapADifferentManagerAllocated()
    {
        var allocating = new D2DRenderTargetManager(IntPtr.Zero);
        var other = new D2DRenderTargetManager(IntPtr.Zero);
        RetainedBitmap? foreign = null;
        bool? permitted = null;

        D2DOffscreenHarness.Render(64, ctx => foreign = ctx.CreateRetainedBitmap(16, 16), renderTargetManager: allocating);
        D2DOffscreenHarness.Render(64, ctx => permitted = ctx.CanDrawRetainedBitmap(foreign!), renderTargetManager: other);

        Assert.False(permitted);
        foreign!.Dispose();
    }

    [Fact]
    public void AContextWithNoManagerMayNotDrawAnyRetainedBitmap()
    {
        var allocating = new D2DRenderTargetManager(IntPtr.Zero);
        RetainedBitmap? bitmap = null;
        bool? permitted = null;

        D2DOffscreenHarness.Render(64, ctx => bitmap = ctx.CreateRetainedBitmap(16, 16), renderTargetManager: allocating);
        D2DOffscreenHarness.Render(64, ctx => permitted = ctx.CanDrawRetainedBitmap(bitmap!));

        Assert.False(permitted);
        bitmap!.Dispose();
    }

    [Fact]
    public void DrawingAForeignBitmapPaintsNothingAndLeavesTheSurfaceIntact()
    {
        // The guard's whole purpose. Note what this DOES and DOES NOT prove: two ID2D1DCRenderTargets
        // share a resource domain, so without the guard Direct2D would happily draw here and EndDraw
        // would return 0. That is why the assertion is on the GUARD's observable effect — the pixels
        // stay as cleared — and not on an EndDraw failure that this harness cannot produce. The batch-
        // discarding failure the guard prevents needs a GPU target, which no headless test can create.
        var allocating = new D2DRenderTargetManager(IntPtr.Zero);
        var other = new D2DRenderTargetManager(IntPtr.Zero);
        RetainedBitmap? foreign = null;

        D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                foreign = ctx.CreateRetainedBitmap(16, 16);
                Span<byte> opaqueRed = stackalloc byte[16 * 16 * 4];
                for (int i = 0; i < opaqueRed.Length; i += 4)
                {
                    opaqueRed[i] = 0; // B
                    opaqueRed[i + 1] = 0; // G
                    opaqueRed[i + 2] = 255; // R
                    opaqueRed[i + 3] = 255; // A
                }
                foreign.CopyFromMemory(opaqueRed, 16 * 4, 0, 0, 16, 16);
            },
            renderTargetManager: allocating
        );

        var surface = D2DOffscreenHarness.Render(
            64,
            ctx => ctx.DrawRetainedBitmap(foreign!, 0, 0, 16, 16, 0, 0, 16, 16, BitmapInterpolation.NearestNeighbor),
            renderTargetManager: other
        );

        Assert.True(surface.IsTransparent(8, 8));
        foreign!.Dispose();
    }
}
