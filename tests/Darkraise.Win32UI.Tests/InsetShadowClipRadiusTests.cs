namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// §M #6: the inset-shadow clip must follow the radius the box actually PAINTS
/// (<see cref="BoxStyle.EffectiveRadius"/>), not the raw <see cref="BoxStyle.Radius"/>.
/// A per-edge border collapses the painted corners to square, so a rounded clip there
/// would carve the shadow away from corners the element fills squarely.
/// </summary>
public class InsetShadowClipRadiusTests
{
    private static BoxStyle Style(BorderThickness? thickness, float uniformWidth = 0f) =>
        new()
        {
            Background = new Color(20, 20, 20),
            BorderColor = new Color(80, 80, 80),
            BorderWidth = uniformWidth,
            BorderThickness = thickness,
            Radius = new CornerRadius(10f),
            Shadows = new BoxShadow[] { new(0, 0, 6, 0, new Color(0, 0, 0, 90), Inset: true) },
        };

    [Fact]
    public void PerEdgeBorder_InsetShadow_ClipsSquare_NotRounded()
    {
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.PaintBoxChrome(ctx, Style(new BorderThickness(1, 1, 1, 3)), 120, 60);

        Assert.Empty(ctx.RoundedClips);
        Assert.NotEmpty(ctx.Clips);
    }

    [Fact]
    public void UniformBorder_InsetShadow_StillClipsRounded()
    {
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.PaintBoxChrome(ctx, Style(new BorderThickness(2f), 2f), 120, 60);

        var clip = Assert.Single(ctx.RoundedClips);
        Assert.True(clip.Radius > 0f, "uniform border keeps the painted rounding, so the clip must round too");
    }
}
