using Darkraise.Automation.Interop;
using Darkraise.Automation.Types;
using Darkraise.Automation.Windows;

namespace Darkraise.Automation.Screen;

/// <summary>
/// Utilities for finding pixels and colors on the screen or inside captured images.
/// All screen-coordinate methods work in physical (non-DPI-scaled) pixels.
/// </summary>
public static class ColorFinder
{
    // -------------------------------------------------------------------------
    // Single-pixel getters
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the pixel color at the specified screen coordinates.
    /// </summary>
    public static PixelColor GetPixel(int x, int y)
    {
        var hdc = NativeMethods.GetDC(0);
        try
        {
            return GdiColorToPixelColor(NativeMethods.GetPixel(hdc, x, y));
        }
        finally { NativeMethods.ReleaseDC(0, hdc); }
    }

    /// <summary>
    /// Gets the pixel color at client-area coordinates relative to the specified window.
    /// </summary>
    public static PixelColor GetPixel(WindowHandle window, int x, int y)
    {
        var screen = window.ClientToScreen(new AutoPoint(x, y));
        return GetPixel(screen.X, screen.Y);
    }

    /// <summary>
    /// Gets the pixel color at the given coordinates within a previously captured <see cref="ImageData"/>.
    /// Coordinates are relative to the image origin (0, 0 = top-left).
    /// </summary>
    public static PixelColor GetPixelFromImage(ImageData image, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (x < 0 || x >= image.Width || y < 0 || y >= image.Height)
            throw new ArgumentOutOfRangeException($"Coordinates ({x},{y}) are outside the image bounds ({image.Width}x{image.Height}).");

        // ImageData stores pixels in 0xAARRGGBB format.
        var argb = image[x, y];
        return new PixelColor(
            R: (byte)(argb >> 16),
            G: (byte)(argb >> 8),
            B: (byte)argb,
            A: (byte)(argb >> 24));
    }

    // -------------------------------------------------------------------------
    // Color search – single result
    // -------------------------------------------------------------------------

    /// <summary>
    /// Finds the first pixel matching <paramref name="color"/> (within <paramref name="tolerance"/>)
    /// in the client area of <paramref name="window"/>, optionally restricted to <paramref name="area"/>.
    /// Returns null if no match is found.
    /// </summary>
    public static AutoPoint? FindColor(
        WindowHandle window,
        PixelColor color,
        int tolerance = 0,
        AutoRect? area = null)
    {
        var image = CaptureRegion(window, area);
        var searchArea = area ?? window.ClientRect;

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                if (PixelMatches(image[x, y], color, tolerance))
                    return new AutoPoint(searchArea.Left + x, searchArea.Top + y);
            }
        }
        return null;
    }

    // -------------------------------------------------------------------------
    // Color search – all results
    // -------------------------------------------------------------------------

    /// <summary>
    /// Finds all pixels matching <paramref name="color"/> (within <paramref name="tolerance"/>)
    /// in the client area of <paramref name="window"/>, optionally restricted to <paramref name="area"/>.
    /// Returns an empty array if no match is found.
    /// </summary>
    public static AutoPoint[] FindAllColors(
        WindowHandle window,
        PixelColor color,
        int tolerance = 0,
        AutoRect? area = null)
    {
        var image = CaptureRegion(window, area);
        var searchArea = area ?? window.ClientRect;
        var results = new List<AutoPoint>();

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                if (PixelMatches(image[x, y], color, tolerance))
                    results.Add(new AutoPoint(searchArea.Left + x, searchArea.Top + y));
            }
        }
        return [.. results];
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    /// <summary>Captures the window client area (or a sub-region thereof).</summary>
    static ImageData CaptureRegion(WindowHandle window, AutoRect? area)
        => ScreenCapture.CaptureWindow(window, area);

    /// <summary>
    /// Returns true if the packed 0xAARRGGBB pixel value matches the target color
    /// within the per-channel tolerance.
    /// </summary>
    static bool PixelMatches(uint argbPixel, PixelColor target, int tolerance)
    {
        var r = (byte)(argbPixel >> 16);
        var g = (byte)(argbPixel >> 8);
        var b = (byte)argbPixel;
        return Math.Abs(r - target.R) <= tolerance
            && Math.Abs(g - target.G) <= tolerance
            && Math.Abs(b - target.B) <= tolerance;
    }

    /// <summary>
    /// Converts a GDI pixel value (0x00BBGGRR returned by GetPixel) to a <see cref="PixelColor"/>.
    /// GDI returns CLR_INVALID (0xFFFFFFFF) when the pixel cannot be read.
    /// </summary>
    static PixelColor GdiColorToPixelColor(uint gdiColor)
    {
        // CLR_INVALID – pixel could not be read (e.g. off-screen or access denied).
        if (gdiColor == 0xFFFFFFFF) return default;

        // GDI stores color as 0x00BBGGRR.
        var r = (byte)gdiColor;
        var g = (byte)(gdiColor >> 8);
        var b = (byte)(gdiColor >> 16);
        return new PixelColor(r, g, b);
    }
}
