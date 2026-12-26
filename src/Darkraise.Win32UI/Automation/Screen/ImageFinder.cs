using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Image/color finding on screen using template matching.
/// </summary>
/// <remarks>
/// <para>The <c>minScore</c> searches rank positions by <see cref="ImageMatch.Score"/>: 1 minus the mean per-channel
/// absolute difference over the template's opaque pixels, divided by 255. What they find is what scoring every position
/// finds: a position is skipped only when the averages of its pixel blocks prove that it scores too low.
/// <c>minScore</c> is always passed explicitly. The <c>tolerance</c> searches compare every pixel against a per-channel
/// maximum difference, scan every position, accept a template with no opaque pixel as before, and report the score of
/// what they find.</para>
/// <para>Every search accepts a <see cref="CancellationToken"/>, checked before the capture, once per row and before each
/// comparison of the whole template, so a cancelled search ends with an <see cref="OperationCanceledException"/> instead of
/// scanning to the end. The <c>minScore</c> searches check their arguments first, before the token and before anything is
/// captured.</para>
/// </remarks>
public static class ImageFinder
{
    /// <summary>
    /// The best position of <paramref name="template"/> in <paramref name="haystack"/> whose score reaches
    /// <paramref name="minScore"/>, with its rect in haystack pixels, or null.
    /// </summary>
    /// <exception cref="ArgumentException">The template has no pixel whose alpha is above 0.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="minScore"/> is outside [0, 1].</exception>
    public static ImageMatch? Match(
        ImageData haystack,
        ImageData template,
        double minScore,
        CancellationToken cancellationToken = default
    ) => TemplateMatcher.Match(haystack, template, minScore, cancellationToken);

    /// <summary>
    /// Every position of <paramref name="template"/> in <paramref name="haystack"/> whose score reaches
    /// <paramref name="minScore"/>, best first, dropping each that overlaps a better one; rects in haystack pixels.
    /// </summary>
    /// <exception cref="ArgumentException">The template has no pixel whose alpha is above 0.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="minScore"/> is outside [0, 1].</exception>
    public static IReadOnlyList<ImageMatch> MatchAll(
        ImageData haystack,
        ImageData template,
        double minScore,
        CancellationToken cancellationToken = default
    ) => TemplateMatcher.MatchAll(haystack, template, minScore, cancellationToken);

    /// <summary>Finds the best match of an image in a screen region; the rect is in screen coordinates.</summary>
    /// <remarks>Pass <paramref name="minScore"/> as a double (<c>1.0</c>, not <c>1</c>): a whole-number literal binds to the tolerance overload.</remarks>
    public static ImageMatch? Find(AutoRect area, ImageData template, double minScore, CancellationToken cancellationToken) =>
        FindByScore(area, template, minScore, ScreenCapture.CaptureScreen, cancellationToken);

    /// <summary>Finds the best match of an image in a window's client area; the rect is in screen coordinates.</summary>
    public static ImageMatch? Find(
        WindowHandle window,
        ImageData template,
        double minScore,
        AutoRect? subRect,
        CaptureOptions options,
        CancellationToken cancellationToken
    ) =>
        FindByScoreInWindow(
            template,
            minScore,
            subRect,
            options,
            (rect, captureOptions) => ScreenCapture.CaptureWindow(window, rect, captureOptions),
            () => window.ClientRectInScreen,
            cancellationToken
        );

    /// <summary>Finds every non-overlapping match of an image in a screen region, best first; rects in screen coordinates.</summary>
    /// <remarks>Pass <paramref name="minScore"/> as a double (<c>1.0</c>, not <c>1</c>): a whole-number literal binds to the tolerance overload.</remarks>
    public static IReadOnlyList<ImageMatch> FindAll(
        AutoRect area,
        ImageData template,
        double minScore,
        CancellationToken cancellationToken
    ) => FindAllByScore(area, template, minScore, ScreenCapture.CaptureScreen, cancellationToken);

    /// <summary>Waits for an image to appear in a screen region.</summary>
    /// <exception cref="TimeoutException">No position reached <paramref name="minScore"/> in time.</exception>
    public static ImageMatch Wait(
        AutoRect area,
        ImageData template,
        double minScore,
        double timeoutSeconds,
        CancellationToken cancellationToken
    ) => WaitByScore(area, template, minScore, timeoutSeconds, ScreenCapture.CaptureScreen, cancellationToken);

    /// <summary>Waits for an image to disappear from a screen region; false when it is still there at the timeout.</summary>
    public static bool WaitDisappear(
        AutoRect area,
        ImageData template,
        double minScore,
        double timeoutSeconds,
        CancellationToken cancellationToken
    ) => WaitDisappearByScore(area, template, minScore, timeoutSeconds, ScreenCapture.CaptureScreen, cancellationToken);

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
    ) => FindByTolerance(area, image, tolerance, ScreenCapture.CaptureScreen, cancellationToken);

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
    ) =>
        FindByToleranceInWindow(
            image,
            tolerance,
            subRect,
            options,
            (rect, captureOptions) => ScreenCapture.CaptureWindow(window, rect, captureOptions),
            () => window.ClientRectInScreen,
            cancellationToken
        );

    /// <summary>
    /// Finds all occurrences of an image in a screen region.
    /// </summary>
    public static ImageMatch[] FindAll(
        AutoRect area,
        ImageData image,
        int tolerance = 0,
        CancellationToken cancellationToken = default
    ) => FindAllByTolerance(area, image, tolerance, ScreenCapture.CaptureScreen, cancellationToken);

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
    ) =>
        FindAllByToleranceInWindow(
            image,
            tolerance,
            subRect,
            options,
            (rect, captureOptions) => ScreenCapture.CaptureWindow(window, rect, captureOptions),
            () => window.ClientRectInScreen,
            cancellationToken
        );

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

    // The public searches below with the capture passed in, so tests can hand them images.

    internal static ImageMatch? FindByScore(
        AutoRect area,
        ImageData template,
        double minScore,
        Func<AutoRect, ImageData> capture,
        CancellationToken cancellationToken
    )
    {
        TemplateMatcher.Validate(template, minScore);
        cancellationToken.ThrowIfCancellationRequested();
        var match = Match(capture(area), template, minScore, cancellationToken);
        return match is null ? null : Offset(match, area.Left, area.Top);
    }

    internal static IReadOnlyList<ImageMatch> FindAllByScore(
        AutoRect area,
        ImageData template,
        double minScore,
        Func<AutoRect, ImageData> capture,
        CancellationToken cancellationToken
    )
    {
        TemplateMatcher.Validate(template, minScore);
        cancellationToken.ThrowIfCancellationRequested();
        return
        [
            .. MatchAll(capture(area), template, minScore, cancellationToken).Select(match => Offset(match, area.Left, area.Top)),
        ];
    }

    internal static ImageMatch? FindByScoreInWindow(
        ImageData template,
        double minScore,
        AutoRect? subRect,
        CaptureOptions options,
        Func<AutoRect?, CaptureOptions, ImageData> capture,
        Func<AutoRect> clientRectInScreen,
        CancellationToken cancellationToken
    )
    {
        TemplateMatcher.Validate(template, minScore);
        cancellationToken.ThrowIfCancellationRequested();
        var match = Match(capture(subRect, options), template, minScore, cancellationToken);
        if (match is null)
            return null;
        var origin = WindowOrigin(clientRectInScreen(), subRect);
        return Offset(match, origin.X, origin.Y);
    }

    internal static ImageMatch WaitByScore(
        AutoRect area,
        ImageData template,
        double minScore,
        double timeoutSeconds,
        Func<AutoRect, ImageData> capture,
        CancellationToken cancellationToken
    )
    {
        TemplateMatcher.Validate(template, minScore);
        var result = AutomationWait.WaitFor<ImageMatch>(
            timeoutSeconds,
            () => FindByScore(area, template, minScore, capture, cancellationToken),
            cancellationToken
        );
        return result ?? throw new TimeoutException($"Image not found within {timeoutSeconds}s");
    }

    internal static bool WaitDisappearByScore(
        AutoRect area,
        ImageData template,
        double minScore,
        double timeoutSeconds,
        Func<AutoRect, ImageData> capture,
        CancellationToken cancellationToken
    )
    {
        TemplateMatcher.Validate(template, minScore);
        return AutomationWait.WaitFor(
            timeoutSeconds,
            () => FindByScore(area, template, minScore, capture, cancellationToken) is null,
            cancellationToken
        );
    }

    internal static ImageMatch? FindByToleranceInWindow(
        ImageData image,
        int tolerance,
        AutoRect? subRect,
        CaptureOptions options,
        Func<AutoRect?, CaptureOptions, ImageData> capture,
        Func<AutoRect> clientRectInScreen,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var match = FindInImage(capture(subRect, options), image, tolerance, cancellationToken);
        if (match is null)
            return null;
        var origin = WindowOrigin(clientRectInScreen(), subRect);
        return Offset(match, origin.X, origin.Y);
    }

    internal static ImageMatch[] FindAllByToleranceInWindow(
        ImageData image,
        int tolerance,
        AutoRect? subRect,
        CaptureOptions options,
        Func<AutoRect?, CaptureOptions, ImageData> capture,
        Func<AutoRect> clientRectInScreen,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var matches = FindAllInImage(capture(subRect, options), image, tolerance, cancellationToken);
        var origin = WindowOrigin(clientRectInScreen(), subRect);
        return [.. matches.Select(match => Offset(match, origin.X, origin.Y))];
    }

    // Where pixel (0, 0) of a capture of the window's client area, or of subRect within it, lies on the screen.
    static AutoPoint WindowOrigin(AutoRect clientInScreen, AutoRect? subRect) =>
        new(clientInScreen.Left + (subRect?.Left ?? 0), clientInScreen.Top + (subRect?.Top ?? 0));

    internal static ImageMatch? FindByTolerance(
        AutoRect area,
        ImageData image,
        int tolerance,
        Func<AutoRect, ImageData> capture,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var match = FindInImage(capture(area), image, tolerance, cancellationToken);
        return match is null ? null : Offset(match, area.Left, area.Top);
    }

    internal static ImageMatch[] FindAllByTolerance(
        AutoRect area,
        ImageData image,
        int tolerance,
        Func<AutoRect, ImageData> capture,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return
        [
            .. FindAllInImage(capture(area), image, tolerance, cancellationToken)
                .Select(match => Offset(match, area.Left, area.Top)),
        ];
    }

    /// <summary>The first tolerance match in <paramref name="screenshot"/> with its score, in screenshot pixels.</summary>
    internal static ImageMatch? FindInImage(
        ImageData screenshot,
        ImageData image,
        int tolerance,
        CancellationToken cancellationToken
    )
    {
        var position = FindInPixels(screenshot, image, tolerance, cancellationToken);
        return position is null ? null : Scored(screenshot, image, position.Value);
    }

    /// <summary>Every non-overlapping tolerance match in <paramref name="screenshot"/> with its score, in screenshot pixels.</summary>
    internal static ImageMatch[] FindAllInImage(
        ImageData screenshot,
        ImageData image,
        int tolerance,
        CancellationToken cancellationToken
    ) =>
        [
            .. FindAllInPixels(screenshot, image, tolerance, cancellationToken)
                .Select(position => Scored(screenshot, image, position)),
        ];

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
        cancellationToken.ThrowIfCancellationRequested();
        if (template.Width > screenshot.Width || template.Height > screenshot.Height)
            return null;

        var maxX = screenshot.Width - template.Width;
        var maxY = screenshot.Height - template.Height;

        for (int sy = 0; sy <= maxY; sy++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int sx = 0; sx <= maxX; sx++)
            {
                cancellationToken.ThrowIfCancellationRequested();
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
        cancellationToken.ThrowIfCancellationRequested();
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
                cancellationToken.ThrowIfCancellationRequested();
                if (MatchAt(screenshot, template, sx, sy, tolerance))
                {
                    results.Add(new AutoPoint(sx, sy));
                    sx += template.Width - 1; // skip past this match to avoid overlaps
                }
            }
        }
        return results;
    }

    internal static bool ColorsMatch(uint a, uint b, int tolerance)
    {
        if (tolerance == 0)
            return (a & 0x00FFFFFF) == (b & 0x00FFFFFF);

        var dr = Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF));
        var dg = Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF));
        var db = Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF));

        return dr <= tolerance && dg <= tolerance && db <= tolerance;
    }

    static ImageMatch Scored(ImageData screenshot, ImageData image, AutoPoint position) =>
        new(
            AutoRect.FromXYWH(position.X, position.Y, image.Width, image.Height),
            TemplateMatcher.ScoreAt(screenshot, image, position.X, position.Y)
        );

    static ImageMatch Offset(ImageMatch match, int dx, int dy) => new(match.Rect.Offset(dx, dy), match.Score);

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
}
