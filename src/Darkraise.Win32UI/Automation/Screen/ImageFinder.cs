using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Image/color finding on screen using template matching.
/// </summary>
/// <remarks>
/// Every search accepts a <see cref="CancellationToken"/>, checked before the capture and once per screenshot row,
/// so a cancelled search ends with an <see cref="OperationCanceledException"/> instead of scanning to the end.
/// </remarks>
public static class ImageFinder
{
    /// <summary>
    /// Finds an image in a screen region.
    /// </summary>
    /// <param name="area">Screen area to search in.</param>
    /// <param name="image">Template image to find.</param>
    /// <param name="tolerance">Color difference tolerance per channel (0-255). Default 0 = exact match.</param>
    /// <param name="cancellationToken">Ends the search early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>Match result or null if not found.</returns>
    public static ImageMatch? Find(
        AutoRect area,
        ImageData image,
        int tolerance = 0,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var screenshot = ScreenCapture.CaptureScreen(area);
        var pos = FindInPixels(screenshot, image, tolerance, cancellationToken);
        if (pos is null)
            return null;

        var rect = new AutoRect(
            area.Left + pos.Value.X,
            area.Top + pos.Value.Y,
            area.Left + pos.Value.X + image.Width,
            area.Top + pos.Value.Y + image.Height
        );
        return new ImageMatch(rect);
    }

    /// <summary>
    /// Finds an image in a window's client area.
    /// </summary>
    public static ImageMatch? Find(
        WindowHandle window,
        ImageData image,
        AutoRect? subRect = null,
        int tolerance = 0,
        CaptureOptions options = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var screenshot = ScreenCapture.CaptureWindow(window, subRect, options);
        var pos = FindInPixels(screenshot, image, tolerance, cancellationToken);
        if (pos is null)
            return null;

        var clientScreen = window.ClientRectInScreen;
        var offsetX = subRect?.Left ?? 0;
        var offsetY = subRect?.Top ?? 0;

        var rect = new AutoRect(
            clientScreen.Left + offsetX + pos.Value.X,
            clientScreen.Top + offsetY + pos.Value.Y,
            clientScreen.Left + offsetX + pos.Value.X + image.Width,
            clientScreen.Top + offsetY + pos.Value.Y + image.Height
        );
        return new ImageMatch(rect);
    }

    /// <summary>
    /// Finds all occurrences of an image in a screen region.
    /// </summary>
    public static ImageMatch[] FindAll(
        AutoRect area,
        ImageData image,
        int tolerance = 0,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var screenshot = ScreenCapture.CaptureScreen(area);
        var positions = FindAllInPixels(screenshot, image, tolerance, cancellationToken);
        var results = new ImageMatch[positions.Count];
        for (int i = 0; i < positions.Count; i++)
        {
            var p = positions[i];
            results[i] = new ImageMatch(
                new AutoRect(area.Left + p.X, area.Top + p.Y, area.Left + p.X + image.Width, area.Top + p.Y + image.Height)
            );
        }
        return results;
    }

    /// <summary>
    /// Finds all occurrences of an image in a window's client area.
    /// </summary>
    public static ImageMatch[] FindAll(
        WindowHandle window,
        ImageData image,
        AutoRect? subRect = null,
        int tolerance = 0,
        CaptureOptions options = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var screenshot = ScreenCapture.CaptureWindow(window, subRect, options);
        var positions = FindAllInPixels(screenshot, image, tolerance, cancellationToken);
        var clientScreen = window.ClientRectInScreen;
        var offsetX = subRect?.Left ?? 0;
        var offsetY = subRect?.Top ?? 0;

        var results = new ImageMatch[positions.Count];
        for (int i = 0; i < positions.Count; i++)
        {
            var p = positions[i];
            results[i] = new ImageMatch(
                new AutoRect(
                    clientScreen.Left + offsetX + p.X,
                    clientScreen.Top + offsetY + p.Y,
                    clientScreen.Left + offsetX + p.X + image.Width,
                    clientScreen.Top + offsetY + p.Y + image.Height
                )
            );
        }
        return results;
    }

    /// <summary>
    /// Finds a specific pixel color in a screen region.
    /// </summary>
    /// <param name="area">Screen area to search.</param>
    /// <param name="color">Color to find in 0xAARRGGBB format.</param>
    /// <param name="tolerance">Color tolerance per channel.</param>
    /// <param name="cancellationToken">Ends the search early with an <see cref="OperationCanceledException"/>.</param>
    public static ImageMatch? FindColor(
        AutoRect area,
        uint color,
        int tolerance = 0,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var screenshot = ScreenCapture.CaptureScreen(area);

        for (int y = 0; y < screenshot.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < screenshot.Width; x++)
            {
                if (ColorsMatch(screenshot[x, y], color, tolerance))
                {
                    return new ImageMatch(new AutoRect(area.Left + x, area.Top + y, area.Left + x + 1, area.Top + y + 1));
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Waits for an image to appear in a screen region.
    /// </summary>
    public static ImageMatch Wait(
        double timeoutSeconds,
        AutoRect area,
        ImageData image,
        int tolerance = 0,
        CancellationToken cancellationToken = default
    )
    {
        var result = AutomationWait.WaitFor<ImageMatch>(
            timeoutSeconds,
            () => Find(area, image, tolerance, cancellationToken),
            cancellationToken
        );
        return result ?? throw new TimeoutException($"Image not found within {timeoutSeconds}s");
    }

    /// <summary>
    /// Waits for an image to appear in a window.
    /// </summary>
    public static ImageMatch Wait(
        double timeoutSeconds,
        WindowHandle window,
        ImageData image,
        AutoRect? subRect = null,
        int tolerance = 0,
        CaptureOptions options = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    )
    {
        var result = AutomationWait.WaitFor<ImageMatch>(
            timeoutSeconds,
            () => Find(window, image, subRect, tolerance, options, cancellationToken),
            cancellationToken
        );
        return result ?? throw new TimeoutException($"Image not found within {timeoutSeconds}s");
    }

    /// <summary>
    /// Waits for an image to disappear from a screen region.
    /// </summary>
    public static bool WaitDisappear(
        double timeoutSeconds,
        AutoRect area,
        ImageData image,
        int tolerance = 0,
        CancellationToken cancellationToken = default
    )
    {
        return AutomationWait.WaitFor(
            timeoutSeconds,
            () => Find(area, image, tolerance, cancellationToken) is null,
            cancellationToken
        );
    }

    /// <summary>
    /// Waits for an image to disappear from a window.
    /// </summary>
    public static bool WaitDisappear(
        double timeoutSeconds,
        WindowHandle window,
        ImageData image,
        AutoRect? subRect = null,
        int tolerance = 0,
        CaptureOptions options = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    )
    {
        return AutomationWait.WaitFor(
            timeoutSeconds,
            () => Find(window, image, subRect, tolerance, options, cancellationToken) is null,
            cancellationToken
        );
    }

    /// <summary>
    /// Pixel-by-pixel template matching — returns first match.
    /// </summary>
    internal static AutoPoint? FindInPixels(
        ImageData screenshot,
        ImageData template,
        int tolerance,
        CancellationToken cancellationToken = default
    )
    {
        if (template.Width > screenshot.Width || template.Height > screenshot.Height)
            return null;

        var maxX = screenshot.Width - template.Width;
        var maxY = screenshot.Height - template.Height;

        for (int sy = 0; sy <= maxY; sy++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int sx = 0; sx <= maxX; sx++)
            {
                if (MatchAt(screenshot, template, sx, sy, tolerance))
                    return new AutoPoint(sx, sy);
            }
        }
        return null;
    }

    /// <summary>
    /// Pixel-by-pixel template matching — returns all non-overlapping matches.
    /// </summary>
    internal static List<AutoPoint> FindAllInPixels(
        ImageData screenshot,
        ImageData template,
        int tolerance,
        CancellationToken cancellationToken = default
    )
    {
        var results = new List<AutoPoint>();
        if (template.Width > screenshot.Width || template.Height > screenshot.Height)
            return results;

        var maxX = screenshot.Width - template.Width;
        var maxY = screenshot.Height - template.Height;

        for (int sy = 0; sy <= maxY; sy++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int sx = 0; sx <= maxX; sx++)
            {
                if (MatchAt(screenshot, template, sx, sy, tolerance))
                {
                    results.Add(new AutoPoint(sx, sy));
                    sx += template.Width - 1; // skip past this match to avoid overlaps
                }
            }
        }
        return results;
    }

    static bool MatchAt(ImageData screenshot, ImageData template, int startX, int startY, int tolerance)
    {
        for (int ty = 0; ty < template.Height; ty++)
        {
            for (int tx = 0; tx < template.Width; tx++)
            {
                var sp = screenshot[startX + tx, startY + ty];
                var tp = template[tx, ty];

                // Skip fully transparent template pixels
                if ((tp >> 24) == 0)
                    continue;

                if (!ColorsMatch(sp, tp, tolerance))
                    return false;
            }
        }
        return true;
    }

    static bool ColorsMatch(uint a, uint b, int tolerance)
    {
        if (tolerance == 0)
            return (a & 0x00FFFFFF) == (b & 0x00FFFFFF);

        var dr = Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF));
        var dg = Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF));
        var db = Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF));

        return dr <= tolerance && dg <= tolerance && db <= tolerance;
    }
}
