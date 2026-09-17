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

    internal int BackgroundDrawCountForTests { get; private set; }

    /// <summary>What actually reached the device for the dot pattern: tile blits, not dots. The dot
    /// count stays on <see cref="BackgroundDrawCountForTests"/>; this is what the cost follows.</summary>
    internal int BackgroundBlitCountForTests { get; private set; }

    /// <summary>Roughly how wide a dot tile should be, in device pixels. Big enough that a screenful
    /// takes a few hundred blits rather than tens of thousands, small enough that the tile is cheap
    /// to raster and to keep resident.</summary>
    private const int DotTileTarget = 128;

    private byte[]? _dotTile;

    private (int GapX, int GapY, int Cells, int Radius, int Color) _dotTileKey = (-1, -1, -1, -1, 0);

    /// <summary>
    /// Paint the dot pattern by blitting a cached tile instead of drawing one ellipse per dot.
    /// <para/>
    /// One ellipse per dot cost 0.75 microseconds and the pattern runs to some 98,000 dots just above
    /// the legibility cutoff: 25 to 90 ms on EVERY frame, pan and hover included, which is what held
    /// the working zoom band at 12-25 fps. The tile is rastered once per zoom and reused across pans.
    /// <para/>
    /// The raster is cached at whole-pixel resolution; its destination period retains the exact
    /// transformed grid spacing. Rounding every cell's period would accumulate drift away from
    /// the positions snapping uses. Dot centres sit inside the tile to avoid edge seams.
    /// </summary>
    private void PaintDots(
        IDrawingContext ctx,
        GraphPoint canvasTopLeft,
        GraphPoint canvasBottomRight,
        float startX,
        float startY,
        float gapX,
        float gapY,
        int columns,
        int rows,
        Color color
    )
    {
        BackgroundBlitCountForTests = 0;
        if (columns <= 0 || rows <= 0)
            return;

        var (deviceOriginX, deviceOriginY) = ctx.TransformPoint(0f, 0f);
        var (nextX, _) = ctx.TransformPoint(gapX, 0f);
        var (_, nextY) = ctx.TransformPoint(0f, gapY);
        float periodX = MathF.Abs(nextX - deviceOriginX);
        float periodY = MathF.Abs(nextY - deviceOriginY);
        if (!float.IsFinite(periodX) || !float.IsFinite(periodY) || periodX <= 0 || periodY <= 0)
            return;
        if (MathF.Max(periodX, periodY) > DotTileTarget)
        {
            for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
                ctx.FillEllipse(
                    startX + column * gapX - DotRadius,
                    startY + row * gapY - DotRadius,
                    2 * DotRadius,
                    2 * DotRadius,
                    color
                );
            return;
        }

        // The canvas's own corners in device space. Width and Height are logical and canvas-relative;
        // once the transform is reset the loop runs in window-relative device pixels, so a canvas
        // mounted away from the window origin, or shown on a scaled display, must be bounded by
        // these and not by its size.
        var (deviceLeft, deviceTop) = ctx.TransformPoint(canvasTopLeft.X, canvasTopLeft.Y);
        var (deviceRight, deviceBottom) = ctx.TransformPoint(canvasBottomRight.X, canvasBottomRight.Y);

        // The tile is drawn at DIP coordinates, so raster it at the target's pixels per DIP; a DIP-sized
        // raster would be stretched and blurred by any DPI or zoom above 1.
        float pixelScale = ctx.PixelScale;
        int gapDeviceX = Math.Max(1, (int)MathF.Round(periodX * pixelScale));
        int gapDeviceY = Math.Max(1, (int)MathF.Round(periodY * pixelScale));
        int radius = Math.Max(1, (int)MathF.Round(DotRadius * periodX / gapX * pixelScale));
        int cells = Math.Max(1, DotTileTarget / Math.Max(gapDeviceX, gapDeviceY));
        int tileWidth = gapDeviceX * cells;
        int tileHeight = gapDeviceY * cells;

        var key = (gapDeviceX, gapDeviceY, cells, radius, color.ToArgb());
        if (_dotTile is null || _dotTileKey != key)
        {
            // A NEW array, never a mutated one: the Direct2D backend caches its upload against the
            // array reference, so writing into the old one would keep showing the old tile.
            _dotTile = RasterDotTile(tileWidth, tileHeight, gapDeviceX, gapDeviceY, cells, radius, color);
            _dotTileKey = key;
        }

        // Where the pattern's first dot lands on the device, and the tile origin that puts it there:
        // a dot sits at the centre of its cell, so the tile starts half a cell before it.
        var (firstX, firstY) = ctx.TransformPoint(startX, startY);
        float tilePeriodX = cells * periodX;
        float tilePeriodY = cells * periodY;
        float tileOriginX = firstX - periodX / 2;
        float tileOriginY = firstY - periodY / 2;

        // The pattern starts at or before the visible area by construction, but a tile spans several
        // cells, so step back to the first tile that can still touch the canvas.
        if (tileOriginX > deviceLeft)
            tileOriginX -= MathF.Ceiling((tileOriginX - deviceLeft) / tilePeriodX) * tilePeriodX;
        if (tileOriginY > deviceTop)
            tileOriginY -= MathF.Ceiling((tileOriginY - deviceTop) / tilePeriodY) * tilePeriodY;
        int tileColumns = Math.Clamp((int)MathF.Ceiling((deviceRight - tileOriginX) / tilePeriodX), 0, columns / cells + 3);
        int tileRows = Math.Clamp((int)MathF.Ceiling((deviceBottom - tileOriginY) / tilePeriodY), 0, rows / cells + 3);

        uint state = ctx.SaveState();
        try
        {
            ctx.ResetTransform();
            for (int row = 0; row < tileRows; row++)
            {
                for (int column = 0; column < tileColumns; column++)
                {
                    ctx.DrawImageData(
                        _dotTile,
                        tileWidth,
                        tileHeight,
                        tileOriginX + column * tilePeriodX,
                        tileOriginY + row * tilePeriodY,
                        tilePeriodX,
                        tilePeriodY
                    );
                    BackgroundBlitCountForTests++;
                }
            }
        }
        finally
        {
            ctx.RestoreState(state);
        }
    }

    /// <summary>
    /// One tile of the dot pattern as premultiplied BGRA, dots centred in their cells and
    /// antialiased by pixel coverage - the same soft edge the ellipse call produced.
    /// </summary>
    private static byte[] RasterDotTile(int width, int height, int gapX, int gapY, int cells, int radius, Color color)
    {
        var pixels = new byte[width * height * 4];
        float edge = radius + 0.5f;

        for (int cellY = 0; cellY < cells; cellY++)
        {
            float centreY = (cellY * gapY) + (gapY / 2f);
            for (int cellX = 0; cellX < cells; cellX++)
            {
                float centreX = (cellX * gapX) + (gapX / 2f);
                int minX = Math.Max(0, (int)MathF.Floor(centreX - edge));
                int maxX = Math.Min(width - 1, (int)MathF.Ceiling(centreX + edge));
                int minY = Math.Max(0, (int)MathF.Floor(centreY - edge));
                int maxY = Math.Min(height - 1, (int)MathF.Ceiling(centreY + edge));

                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        float dx = (x + 0.5f) - centreX;
                        float dy = (y + 0.5f) - centreY;
                        float coverage = Math.Clamp(edge - MathF.Sqrt((dx * dx) + (dy * dy)), 0f, 1f);
                        if (coverage <= 0f)
                            continue;

                        float alpha = coverage * (color.A / 255f);
                        byte a = (byte)MathF.Round(alpha * 255f);
                        int i = ((y * width) + x) * 4;

                        // Strongest coverage wins rather than blending: cells never overlap, so a
                        // pixel belongs to at most one dot.
                        if (a <= pixels[i + 3])
                            continue;

                        pixels[i] = (byte)MathF.Round(color.B * alpha);
                        pixels[i + 1] = (byte)MathF.Round(color.G * alpha);
                        pixels[i + 2] = (byte)MathF.Round(color.R * alpha);
                        pixels[i + 3] = a;
                    }
                }
            }
        }

        return pixels;
    }

    /// <summary>Counts calls that actually invalidated for a background change, for test verification only.</summary>
    internal int BackgroundInvalidateCountForTests { get; private set; }

    /// <summary>
    /// The pattern's spacing per axis. Spec 2 6.1's whole point is that the default gap follows
    /// SnapGrid so what the user sees is what snapping does — which a single scalar broke on any
    /// non-square grid: a 20x10 grid tiled 20x20 while snapping moved 20x10, so half the marks sat
    /// at positions nothing could snap to.
    /// </summary>
    private (float X, float Y) EffectiveBackgroundGap =>
        (
            MathF.Max(1f, Options.Chrome.GridSpacing?.X ?? Options.Viewport.SnapGrid.Width),
            MathF.Max(1f, Options.Chrome.GridSpacing?.Y ?? Options.Viewport.SnapGrid.Height)
        );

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
        if (Options.Chrome.Background == GraphBackground.None)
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

        switch (Options.Chrome.Background)
        {
            case GraphBackground.Dots:
                // The count still reports the PATTERN — how many dots the backdrop contains — because
                // that is the geometry worth pinning. What reaches the device is counted separately.
                BackgroundDrawCountForTests = columns * rows;
                PaintDots(ctx, topLeft, bottomRight, startX, startY, gapX, gapY, columns, rows, color);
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
