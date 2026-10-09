namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RetainedBitmapCopyTests
{
    public RetainedBitmapCopyTests() => ThemeManager.Initialize();

    private static byte[] Fill(int w, int h, byte b, byte g, byte r)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i] = b;
            buf[i + 1] = g;
            buf[i + 2] = r;
            buf[i + 3] = 0xFF;
        }
        return buf;
    }

    [Fact]
    public void CopyFromMemory_RejectsBadRect()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                using RetainedBitmap bmp = ctx.CreateRetainedBitmap(32, 32);
                var px = Fill(8, 8, 0, 0, 0xFF);
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    bmp.CopyFromMemory(px, 8 * 4, dstX: 30, dstY: 0, width: 8, height: 8)
                );
            },
            manager
        );
    }

    [Fact]
    public void CopyFromMemory_AccumulatesUploadedBytes()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                using RetainedBitmap bmp = ctx.CreateRetainedBitmap(32, 32);
                Assert.Equal(0, bmp.UploadedByteCount);
                var quad = Fill(16, 16, 0, 0, 0xFF);
                bmp.CopyFromMemory(quad, 16 * 4, 0, 0, 16, 16);
                Assert.Equal(16 * 16 * 4, bmp.UploadedByteCount);
                bmp.CopyFromMemory(quad, 16 * 4, 16, 0, 16, 16);
                Assert.Equal(2 * 16 * 16 * 4, bmp.UploadedByteCount);
            },
            manager
        );
    }

    [Fact]
    public void FullRectCopy_ClearsContentLost()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                using RetainedBitmap bmp = ctx.CreateRetainedBitmap(32, 32);
                bmp.IsContentLost = true;
                bmp.CopyFromMemory(Fill(32, 32, 0, 0, 0xFF), 32 * 4, 0, 0, 32, 32);
                Assert.False(bmp.IsContentLost);
            },
            manager
        );
    }

    // Vacuity guard: proves CopyFromMemory is a REGION upload, not a full-bitmap overwrite, and that
    // UploadedByteCount tracks exactly the region's byte size (not the whole bitmap). Paints the whole
    // 32x32 bitmap green via one full-rect copy, then a red 8x8 patch at (4,4) via a second, smaller
    // copy; reads the composited bitmap back and asserts both the patch and its untouched surroundings.
    // A no-op (or whole-bitmap-overwriting) CopyFromMemory fails this test — see report for the
    // discrimination-proof run.
    [Fact]
    public void CopyFromMemory_IsRegionScoped_NotFullBitmapOverwrite()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Surface surface = D2DOffscreenHarness.Render(
            32,
            ctx =>
            {
                using RetainedBitmap bmp = ctx.CreateRetainedBitmap(32, 32);
                bmp.CopyFromMemory(Fill(32, 32, 0, 0xFF, 0), 32 * 4, 0, 0, 32, 32); // green background
                bmp.CopyFromMemory(Fill(8, 8, 0, 0, 0xFF), 8 * 4, 4, 4, 8, 8); // red 8x8 patch at (4,4)

                Assert.Equal((long)(32 * 32 + 8 * 8) * 4, bmp.UploadedByteCount);

                ctx.DrawRawBitmapForReadback(bmp.NativeBitmap, bmp.Width, bmp.Height);
            },
            manager
        );

        // Inside the patch: red.
        var inside = surface.At(6, 6);
        Assert.Equal(0xFF, inside.R);
        Assert.Equal(0, inside.G);
        Assert.Equal(0, inside.B);

        // Outside the patch: still green — proves the second CopyFromMemory did not touch it.
        var outside = surface.At(20, 20);
        Assert.Equal(0xFF, outside.G);
        Assert.Equal(0, outside.R);
        Assert.Equal(0, outside.B);
    }
}
