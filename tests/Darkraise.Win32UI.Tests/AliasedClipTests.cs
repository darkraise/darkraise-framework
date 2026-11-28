namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;

public class AliasedClipTests
{
    private static readonly Color Blue = new(0, 0, 255);
    private static readonly Color Red = new(255, 0, 0);
    private static readonly Color Green = new(0, 255, 0);

    private static bool IsExactly(D2DOffscreenHarness.Surface surface, int x, int y, Color color)
    {
        var (b, g, r, a) = surface.At(x, y);
        return b == color.B && g == color.G && r == color.R && a == 255;
    }

    private static int BlendedPixels(D2DOffscreenHarness.Surface surface)
    {
        int blended = 0;
        for (int y = 0; y < surface.Size; y++)
        for (int x = 0; x < surface.Size; x++)
            if (!IsExactly(surface, x, y, Blue) && !IsExactly(surface, x, y, Red))
                blended++;
        return blended;
    }

    private static D2DOffscreenHarness.Surface RenderFractionalClip(bool aliased) =>
        D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                ctx.FillRectangle(0, 0, 64, 64, Blue);
                ctx.SetClip(10.33f, 10.33f, 20f, 20f, aliased);
                ctx.FillRectangle(0, 0, 64, 64, Red);
                ctx.ResetClip();
            },
            dpi: 144f
        );

    [Fact]
    public void an_aliased_fractional_clip_leaves_no_partial_edge_pixels()
    {
        Assert.Equal(0, BlendedPixels(RenderFractionalClip(aliased: true)));
        Assert.True(BlendedPixels(RenderFractionalClip(aliased: false)) > 0);
    }

    [Fact]
    public void clear_inside_a_clip_keeps_the_pixels_outside()
    {
        var surface = D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                ctx.FillRectangle(0, 0, 64, 64, Blue);
                ctx.SetClip(8f, 8f, 16f, 16f, aliased: true);
                ctx.Clear(Green);
                ctx.ResetClip();
            }
        );

        Assert.True(IsExactly(surface, 16, 16, Green));
        Assert.True(IsExactly(surface, 2, 2, Blue));
        Assert.True(IsExactly(surface, 40, 40, Blue));
    }

    [Fact]
    public void the_clip_mode_survives_a_layer_and_the_clip_suspension()
    {
        string? path = null;
        var surface = D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                ctx.FillRectangle(0, 0, 64, 64, Blue);
                ctx.SetClip(10.33f, 10.33f, 20f, 20f, aliased: true);
                ctx.PushOpacity(1f);
                ctx.FillRoundedRectBackdropBlur(12f, 12f, 8f, 8f, new CornerRadius(0, 0, 0, 0), 4f, Blue);
                path = ctx.LastBackdropBlurPathForTests;
                ctx.PopOpacity();
                ctx.FillRectangle(0, 0, 64, 64, Red);
                ctx.ResetClip();
            },
            dpi: 144f,
            createDeviceContext: true
        );

        Assert.Equal("gaussian", path);
        Assert.Equal(0, BlendedPixels(surface));
    }

    [Fact]
    public void the_recorder_records_aliased_clips_and_clears()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.SetClip(1.5f, 2f, 3f, 4f, aliased: true);
        ctx.Clear(Red);

        var clip = Assert.Single(recorder.ClipsF);
        Assert.Equal((1.5f, 2f, 3f, 4f, true), (clip.X, clip.Y, clip.W, clip.H, clip.Aliased));
        var clear = Assert.Single(recorder.Clears);
        Assert.Equal(Red, clear.Color);
        Assert.True(clear.Sequence > clip.Sequence);
    }
}
