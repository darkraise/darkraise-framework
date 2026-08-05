namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    /// <summary>
    /// Below this many logical units between pattern points the backdrop reads as noise, and the
    /// loop that draws it grows without bound as zoom falls. Both problems end at the same place.
    /// </summary>
    [ThemeExempt("legibility floor for the backdrop pattern, and the bound on its draw loop")]
    private const float MinOnScreenGap = 4f;

    [ThemeExempt("radius of a backdrop dot in logical units - pattern geometry, not themed chrome")]
    private const float DotRadius = 1f;

    private GraphBackground _background = GraphBackground.None;

    /// <summary>The backdrop pattern. Defaults to <see cref="GraphBackground.None"/>.</summary>
    public GraphBackground Background
    {
        get => _background;
        set
        {
            if (_background == value)
                return;
            _background = value;
            Invalidate();
        }
    }

    /// <summary>Pattern spacing in graph units. Null tracks <see cref="SnapGrid"/>.</summary>
    public float? BackgroundGap { get; set; }

    internal int BackgroundDrawCountForTests { get; private set; }

    private float EffectiveBackgroundGap => BackgroundGap ?? MathF.Max(1f, SnapGrid.Width);

    /// <summary>
    /// Paint the backdrop in graph space, so the pattern spreads as the user zooms in - xyflow's
    /// behaviour. The caller has already applied the viewport transform.
    /// </summary>
    private void PaintBackground(IDrawingContext ctx)
    {
        BackgroundDrawCountForTests = 0;
        if (Background == GraphBackground.None)
            return;

        float gap = EffectiveBackgroundGap;
        if (gap * Viewport.Zoom < MinOnScreenGap)
            return;

        var topLeft = ScreenToGraph(0f, 0f);
        var bottomRight = ScreenToGraph(Width, Height);
        float startX = MathF.Floor(topLeft.X / gap) * gap;
        float startY = MathF.Floor(topLeft.Y / gap) * gap;
        var color = Tokens.Border;

        for (float x = startX; x <= bottomRight.X; x += gap)
        for (float y = startY; y <= bottomRight.Y; y += gap)
        {
            ctx.FillEllipse(x - DotRadius, y - DotRadius, DotRadius * 2f, DotRadius * 2f, color);
            BackgroundDrawCountForTests++;
        }
    }
}
