namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Gradient fills reuse a cached stop collection and brush instead of constructing (and
/// releasing) two COM objects on every fill. These render through a real Direct2D target so a
/// cache that returned the wrong brush would show up as different pixels.
/// </summary>
public class D2DGradientCacheTests
{
    private static LinearGradient Gradient(Color from, Color to) =>
        new((0f, 0f), (1f, 0f), new[] { new GradientStop(0f, from), new GradientStop(1f, to) });

    private static byte[] RenderGradient(LinearGradient gradient, int repeats)
    {
        var surface = D2DOffscreenHarness.Render(
            32,
            ctx =>
            {
                for (var i = 0; i < repeats; i++)
                    ctx.FillRoundedRectGradient(0, 0, 32, 32, CornerRadius.Zero, gradient);
            }
        );

        return surface.Bgra;
    }

    [Fact]
    public void RepeatedFill_ProducesTheSamePixelsAsASingleFill()
    {
        var gradient = Gradient(Color.FromArgb(255, 255, 0, 0), Color.FromArgb(255, 0, 0, 255));

        var once = RenderGradient(gradient, 1);
        var manyTimes = RenderGradient(gradient, 5);

        // A cache that handed back a stale or wrong brush on the second and later fills would
        // change the result.
        Assert.Equal(once, manyTimes);
    }

    [Fact]
    public void DifferentGradients_DoNotShareABrush()
    {
        var redToBlue = Gradient(Color.FromArgb(255, 255, 0, 0), Color.FromArgb(255, 0, 0, 255));
        var greenToBlack = Gradient(Color.FromArgb(255, 0, 255, 0), Color.FromArgb(255, 0, 0, 0));

        var surface = D2DOffscreenHarness.Render(
            32,
            ctx =>
            {
                // Fill with the first gradient, then the second: the second must win.
                ctx.FillRoundedRectGradient(0, 0, 32, 32, CornerRadius.Zero, redToBlue);
                ctx.FillRoundedRectGradient(0, 0, 32, 32, CornerRadius.Zero, greenToBlack);
            }
        );

        var expected = D2DOffscreenHarness.Render(
            32,
            ctx => ctx.FillRoundedRectGradient(0, 0, 32, 32, CornerRadius.Zero, greenToBlack)
        );

        Assert.Equal(expected.Bgra, surface.Bgra);
    }

    [Fact]
    public void DifferentGeometry_ReflectsTheNewEndpoints()
    {
        var gradient = Gradient(Color.FromArgb(255, 255, 0, 0), Color.FromArgb(255, 0, 0, 255));

        // Fill a narrow strip first so a brush is cached for those endpoints, then the full
        // surface. Keying the brush on geometry as well as stops is what keeps the second fill
        // from reusing the strip's ramp.
        var reused = D2DOffscreenHarness.Render(
            32,
            ctx =>
            {
                ctx.FillRoundedRectGradient(0, 0, 8, 32, CornerRadius.Zero, gradient);
                ctx.FillRoundedRectGradient(0, 0, 32, 32, CornerRadius.Zero, gradient);
            }
        );

        var direct = D2DOffscreenHarness.Render(
            32,
            ctx => ctx.FillRoundedRectGradient(0, 0, 32, 32, CornerRadius.Zero, gradient)
        );

        Assert.Equal(direct.Bgra, reused.Bgra);
    }
}
