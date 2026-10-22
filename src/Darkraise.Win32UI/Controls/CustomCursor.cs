namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;
using PointF = System.Drawing.PointF;

/// <summary>An owned HCURSOR built from premultiplied BGRA with a hotspot. FX-08.</summary>
public sealed class CustomCursor : IDisposable
{
    private IntPtr _handle;

    private CustomCursor(IntPtr handle) => _handle = handle;

    /// <summary>Native HCURSOR; IntPtr.Zero after Dispose.</summary>
    public IntPtr Handle => _handle;

    public static CustomCursor FromBgra(ReadOnlySpan<byte> bgraPremultiplied, int width, int height, int hotspotX, int hotspotY)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Cursor dimensions must be positive.");
        if (bgraPremultiplied.Length < width * height * 4)
            throw new ArgumentException("Pixel buffer too small for the given dimensions.", nameof(bgraPremultiplied));
        IntPtr h = HIconFactory.CreateHCursor(bgraPremultiplied.ToArray(), width, height, hotspotX, hotspotY);
        if (h == IntPtr.Zero)
            throw new InvalidOperationException("CreateIconIndirect failed to build the cursor.");
        return new CustomCursor(h);
    }

    /// <summary>The share of the cursor the glyph slot takes: 20 px of a 32 px cursor.</summary>
    public const float GlyphFraction = 0.625f;

    /// <summary>The share of the cursor the badge slot takes, in the bottom-right corner.</summary>
    public const float BadgeFraction = 0.375f;

    /// <summary>Gap between the bitmap's top-left corner and the glyph slot, so the halo is not cut off.</summary>
    public const int GlyphInset = 1;

    /// <summary>
    /// A cursor drawn from <paramref name="glyph"/> (and an optional <paramref name="badge"/>) at
    /// <paramref name="pixelSize"/>, black over a white halo so it reads on any background.
    /// <paramref name="hotspot"/> is in the glyph's 24-unit icon grid.
    /// </summary>
    public static CustomCursor FromGlyph(CursorGlyph glyph, PointF hotspot, CursorGlyph? badge, int pixelSize)
    {
        var pixels = RenderGlyphPixels(glyph, badge, pixelSize);
        var (x, y) = GlyphHotspot(hotspot, pixelSize);
        IntPtr handle = HIconFactory.CreateHCursor(pixels, pixelSize, pixelSize, x, y);
        if (handle == IntPtr.Zero)
            throw new InvalidOperationException("CreateIconIndirect failed to build the glyph cursor.");
        return new CustomCursor(handle);
    }

    /// <summary>The premultiplied BGRA <see cref="FromGlyph"/> builds its cursor from, for previews.</summary>
    public static byte[] RenderGlyphPixels(CursorGlyph glyph, CursorGlyph? badge, int pixelSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 8);
        D2DFactoryManager.Initialize();
        var rendered = ControlRasterizer.Render(
            pixelSize,
            pixelSize,
            (ctx, _, _) =>
            {
                DrawHaloed(ctx, glyph, GlyphInset, GlyphInset, pixelSize * GlyphFraction);
                if (badge is { } shownBadge)
                {
                    float badgeSlot = pixelSize * BadgeFraction;
                    DrawHaloed(ctx, shownBadge, pixelSize - badgeSlot, pixelSize - badgeSlot, badgeSlot);
                }
            }
        );
        return rendered?.Bgra
            ?? throw new InvalidOperationException($"Direct2D could not rasterize the glyph cursor at {pixelSize} px.");
    }

    internal static (int X, int Y) GlyphHotspot(PointF hotspot, int pixelSize)
    {
        float unit = pixelSize * GlyphFraction / 24f;
        int x = Math.Clamp((int)MathF.Round(GlyphInset + hotspot.X * unit), 0, pixelSize - 1);
        int y = Math.Clamp((int)MathF.Round(GlyphInset + hotspot.Y * unit), 0, pixelSize - 1);
        return (x, y);
    }

    /// <summary>The cursor size Windows uses at <paramref name="dpiScale"/> (32 at 100%).</summary>
    public static int SystemSize(double dpiScale) =>
        SystemSizeFor(
            NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXCURSOR, (uint)Math.Round(96 * dpiScale)),
            dpiScale
        );

    internal static int SystemSizeFor(int metric, double dpiScale) => metric > 0 ? metric : (int)Math.Round(32 * dpiScale);

    // The halo is the glyph itself stamped white one pixel out in every direction, which works for any
    // painter: a CustomIconPainter takes no stroke width that a wider white pass could use.
    [ThemeExempt(
        "a cursor bitmap is drawn by the OS over arbitrary content, so it is theme-independent: black glyph "
            + "over a white halo is the fixed system-cursor look, not a UI surface"
    )]
    private static void DrawHaloed(IDrawingContext ctx, CursorGlyph glyph, float x, float y, float size)
    {
        var halo = new Color(255, 255, 255);
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx != 0 || dy != 0)
                    glyph.Draw(ctx, x + dx, y + dy, size, halo);
            }
        }
        glyph.Draw(ctx, x, y, size, new Color(0, 0, 0));
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            NativeMethods.DestroyCursor(_handle);
            _handle = IntPtr.Zero;
        }
        GC.SuppressFinalize(this);
    }

    ~CustomCursor() => Dispose();
}
