namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

public sealed class RetainedBitmapRasterTests
{
    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void RasterizedShapedTextMatchesDirectPixels(float scale)
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        var direct = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                context.Scale(scale, scale);
                DrawFixture(context);
            }
        );
        var cached = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                Assert.True(((IDrawingContext)context).CanRasterize(96, 96));
                Assert.False(((IDrawingContext)context).CanRasterize(int.MaxValue, 96));
                using var bitmap = ((IDrawingContext)context).Rasterize(
                    96,
                    96,
                    scale,
                    nested =>
                    {
                        Assert.Equal(context.SupportsColorGlyphs, ((Direct2DDrawingContext)nested).SupportsColorGlyphs);
                        DrawFixture(nested);
                    }
                );
                Assert.NotNull(bitmap);
                Assert.True(context.CanDrawRetainedBitmap(bitmap));
                context.DrawRetainedBitmap(bitmap, 0, 0, 96, 96, 0, 0, 96, 96, BitmapInterpolation.NearestNeighbor);
            },
            manager
        );
        Assert.Equal(direct.Bgra, cached.Bgra);
    }

    [Fact]
    public void CallbackFailureDoesNotRegisterAnImageOrPoisonTheParent()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        var surface = D2DOffscreenHarness.Render(
            32,
            context =>
            {
                var error = new InvalidOperationException("Callback failed.");
                Assert.Same(
                    error,
                    Assert.Throws<InvalidOperationException>(() =>
                        ((IDrawingContext)context).Rasterize(16, 16, 1, _ => throw error)
                    )
                );
                Assert.Equal(0, manager.LiveRetainedBitmapCount);
                context.FillRectangle(0, 0, 32, 32, new Color(20, 40, 60));
            },
            manager
        );
        Assert.Equal(((byte)60, (byte)40, (byte)20, (byte)255), surface.At(16, 16));
    }

    [Fact]
    public void UnsupportedContextDoesNotInvokeTheCallback()
    {
        D2DOffscreenHarness.Render(
            32,
            context =>
            {
                Assert.False(((IDrawingContext)context).CanRasterize(16, 16));
                Assert.Null(((IDrawingContext)context).Rasterize(16, 16, 1, _ => throw new InvalidOperationException()));
            }
        );
    }

    [Theory]
    [InlineData(0, 16, 1)]
    [InlineData(16, 0, 1)]
    [InlineData(16, 16, 0)]
    [InlineData(16, 16, float.NaN)]
    public void InvalidDimensionsOrScaleAreRejected(int width, int height, float scale)
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Render(
            32,
            context =>
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    ((IDrawingContext)context).Rasterize(width, height, scale, _ => { })
                ),
            manager
        );
        Assert.Equal(0, manager.LiveRetainedBitmapCount);
    }

    [Fact]
    public void RasterImagesRetainTheirDomainAndReportDeviceLoss()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var other = new D2DRenderTargetManager(IntPtr.Zero);
        RetainedBitmap? bitmap = null;
        try
        {
            D2DOffscreenHarness.Render(
                32,
                context =>
                    bitmap = ((IDrawingContext)context).Rasterize(
                        16,
                        16,
                        1,
                        nested => nested.FillRectangle(0, 0, 16, 16, Color.White)
                    ),
                manager
            );
            Assert.NotNull(bitmap);
            D2DOffscreenHarness.Render(32, context => Assert.False(context.CanDrawRetainedBitmap(bitmap)), other);
            using var replacement = D2DOffscreenHarness.CreateStandaloneRenderTarget(32);
            int losses = 0;
            bitmap.ContentLost += () => losses++;
            manager.SimulateDeviceLoss(replacement.RenderTarget);
            Assert.True(bitmap.IsContentLost);
            Assert.Equal(1, losses);
            Assert.Equal(1, manager.LiveRetainedBitmapCount);
        }
        finally
        {
            bitmap?.Dispose();
        }
    }

    [Fact]
    public void RasterCallbackDoesNotInheritParentTransformOrClip()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        var surface = D2DOffscreenHarness.Render(
            32,
            context =>
            {
                uint state = context.SaveState();
                context.Translate(20, 20);
                context.SetClip(0, 0, 1, 1);
                using var bitmap = ((IDrawingContext)context).Rasterize(
                    16,
                    16,
                    1,
                    nested => nested.FillRectangle(0, 0, 16, 16, Color.White)
                );
                context.RestoreState(state);
                Assert.NotNull(bitmap);
                context.DrawRetainedBitmap(bitmap, 0, 0, 16, 16, 0, 0, 16, 16, BitmapInterpolation.NearestNeighbor);
            },
            manager
        );
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), surface.At(8, 8));
        Assert.True(surface.IsTransparent(20, 20));
    }

    private static void DrawFixture(IDrawingContext context)
    {
        context.FillRectangle(0, 0, 96, 96, Color.Black);
        context.FillRectangle(0, 0, 16, 8, new Color(40, 200, 80));
        var shapedContext = (IShapedTextContext)context;
        using var text = shapedContext.Shape(
            "M界😀",
            "Consolas",
            20,
            0,
            new TextCluster[] { new(0, 1, 16), new(1, 1, 24), new(2, 2, 24) }
        );
        shapedContext.Draw(text, 2, 32, Color.White);
    }
}
