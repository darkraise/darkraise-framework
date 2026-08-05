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

    [ThemeExempt("backdrop stroke width in logical units - pattern geometry, not themed chrome")]
    private const float LineWidth = 1f;

    [ThemeExempt("half-length of a cross tick in logical units - pattern geometry")]
    private const float CrossArm = 3f;

    private GraphBackground _background = GraphBackground.None;

    private float? _backgroundGap;

    /// <summary>The backdrop pattern. Defaults to <see cref="GraphBackground.None"/>.</summary>
    public GraphBackground Background
    {
        get => _background;
        set
        {
            if (_background == value)
                return;
            _background = value;
            InvalidateBackground();
        }
    }

    /// <summary>Pattern spacing in graph units. Null tracks <see cref="SnapGrid"/>.</summary>
    public float? BackgroundGap
    {
        get => _backgroundGap;
        set
        {
            if (_backgroundGap == value)
                return;
            _backgroundGap = value;
            InvalidateBackground();
        }
    }

    internal int BackgroundDrawCountForTests { get; private set; }

    /// <summary>Counts calls that actually invalidated for a background change, for test verification only.</summary>
    internal int BackgroundInvalidateCountForTests { get; private set; }

    /// <summary>
    /// The pattern's spacing per axis. Spec 2 6.1's whole point is that the default gap follows
    /// SnapGrid so what the user sees is what snapping does — which a single scalar broke on any
    /// non-square grid: a 20x10 grid tiled 20x20 while snapping moved 20x10, so half the marks sat
    /// at positions nothing could snap to. An explicit BackgroundGap still applies to both axes.
    /// </summary>
    private (float X, float Y) EffectiveBackgroundGap =>
        BackgroundGap is { } explicitGap
            ? (MathF.Max(1f, explicitGap), MathF.Max(1f, explicitGap))
            : (MathF.Max(1f, SnapGrid.Width), MathF.Max(1f, SnapGrid.Height));

    private void InvalidateBackground()
    {
        BackgroundInvalidateCountForTests++;
        Invalidate();
    }

    /// <summary>
    /// Paint the backdrop in graph space, so the pattern spreads as the user zooms in - xyflow's
    /// behaviour. The caller has already applied the viewport transform.
    /// </summary>
    private void PaintBackground(IDrawingContext ctx)
    {
        BackgroundDrawCountForTests = 0;
        if (Background == GraphBackground.None)
            return;

        var (gapX, gapY) = EffectiveBackgroundGap;
        if (gapX * Viewport.Zoom < MinOnScreenGap || gapY * Viewport.Zoom < MinOnScreenGap)
            return;

        var topLeft = ScreenToGraph(0f, 0f);
        var bottomRight = ScreenToGraph(Width, Height);
        float startX = MathF.Floor(topLeft.X / gapX) * gapX;
        float startY = MathF.Floor(topLeft.Y / gapY) * gapY;
        var color = Tokens.Border;

        // Integer loop counters, not float accumulation: at an extreme pan, topLeft/bottomRight can
        // be large enough that gap's ULP exceeds gap itself, which makes `x += gap` a no-op and the
        // old float-accumulating loop never terminate. Deriving each coordinate from an integer index
        // sidesteps that entirely - an int counter always reaches its bound. The legibility guard
        // above already implies at most Width/MinOnScreenGap on-screen columns (and Height/MinOnScreenGap
        // rows), so that doubles as the sane ceiling for a pathological range, in case the arithmetic
        // below ever produced a huge count some other way.
        const float epsilon = 1e-4f;
        int maxColumns = (int)MathF.Ceiling(Width / MinOnScreenGap) + 1;
        int maxRows = (int)MathF.Ceiling(Height / MinOnScreenGap) + 1;
        int columns = Math.Clamp((int)MathF.Floor((bottomRight.X - startX) / gapX + epsilon) + 1, 0, maxColumns);
        int rows = Math.Clamp((int)MathF.Floor((bottomRight.Y - startY) / gapY + epsilon) + 1, 0, maxRows);

        switch (Background)
        {
            case GraphBackground.Dots:
                for (int i = 0; i < columns; i++)
                {
                    float x = startX + i * gapX;
                    for (int j = 0; j < rows; j++)
                    {
                        float y = startY + j * gapY;
                        ctx.FillEllipse(x - DotRadius, y - DotRadius, DotRadius * 2f, DotRadius * 2f, color);
                        BackgroundDrawCountForTests++;
                    }
                }
                break;

            case GraphBackground.Lines:
                for (int i = 0; i < columns; i++)
                {
                    float x = startX + i * gapX;
                    ctx.DrawLine(x, topLeft.Y, x, bottomRight.Y, color, LineWidth);
                    BackgroundDrawCountForTests++;
                }
                for (int j = 0; j < rows; j++)
                {
                    float y = startY + j * gapY;
                    ctx.DrawLine(topLeft.X, y, bottomRight.X, y, color, LineWidth);
                    BackgroundDrawCountForTests++;
                }
                break;

            case GraphBackground.Cross:
                for (int i = 0; i < columns; i++)
                {
                    float x = startX + i * gapX;
                    for (int j = 0; j < rows; j++)
                    {
                        float y = startY + j * gapY;
                        ctx.DrawLine(x - CrossArm, y, x + CrossArm, y, color, LineWidth);
                        ctx.DrawLine(x, y - CrossArm, x, y + CrossArm, color, LineWidth);
                        BackgroundDrawCountForTests += 2;
                    }
                }
                break;
        }
    }
}
