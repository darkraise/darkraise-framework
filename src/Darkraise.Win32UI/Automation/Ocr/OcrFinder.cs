using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>Finds text on screen through an <see cref="IOcrEngine"/>.</summary>
/// <remarks>
/// A search is one capture, one <see cref="IOcrEngine.Recognize"/> call and a text match. The token is checked
/// before the capture and on both sides of the engine call; the engine call itself cannot be interrupted.
/// </remarks>
public static class OcrFinder
{
    public static OcrResult? Find(
        WindowHandle window,
        OcrText textToFind,
        IOcrEngine engine,
        AutoRect? subRect = null,
        double scale = 0,
        int skip = 0,
        CaptureOptions captureOptions = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    )
    {
        var words = CaptureAndRecognize(
            () => ScreenCapture.CaptureWindow(window, subRect, captureOptions),
            engine,
            scale,
            cancellationToken
        );
        var result = OcrResult.FromWords(words, GetWindowCaptureOrigin(window, subRect));
        if (result == null)
            return null;

        return MatchText(result, textToFind, skip) ? result : null;
    }

    public static OcrResult? Find(
        AutoRect screenArea,
        OcrText textToFind,
        IOcrEngine engine,
        double scale = 0,
        int skip = 0,
        CancellationToken cancellationToken = default
    )
    {
        var words = CaptureAndRecognize(() => ScreenCapture.CaptureScreen(screenArea), engine, scale, cancellationToken);
        var result = OcrResult.FromWords(words, new AutoPoint(screenArea.Left, screenArea.Top));
        if (result == null)
            return null;

        return MatchText(result, textToFind, skip) ? result : null;
    }

    public static OcrResult? Recognize(
        WindowHandle window,
        IOcrEngine engine,
        AutoRect? subRect = null,
        double scale = 2.0,
        CaptureOptions captureOptions = CaptureOptions.Default
    )
    {
        var screenshot = ScreenCapture.CaptureWindow(window, subRect, captureOptions);
        var pngData = ImageEncoder.EncodePng(screenshot);
        var words = engine.Recognize(pngData, scale);
        return OcrResult.FromWords(words, GetWindowCaptureOrigin(window, subRect));
    }

    public static OcrResult? Recognize(AutoRect screenArea, IOcrEngine engine, double scale = 2.0)
    {
        var screenshot = ScreenCapture.CaptureScreen(screenArea);
        var pngData = ImageEncoder.EncodePng(screenshot);
        var words = engine.Recognize(pngData, scale);
        return OcrResult.FromWords(words, new AutoPoint(screenArea.Left, screenArea.Top));
    }

    /// <summary>
    /// Waits until the specified text appears in the window's OCR output or the timeout elapses.
    /// </summary>
    /// <param name="window">Window to capture.</param>
    /// <param name="textToFind">Text to search for.</param>
    /// <param name="engine">OCR engine to use.</param>
    /// <param name="timeoutSeconds">Timeout in seconds. 0 = use default.</param>
    /// <param name="subRect">Optional sub-rectangle within the window.</param>
    /// <param name="scale">OCR scale factor.</param>
    /// <param name="captureOptions">Screen capture method.</param>
    /// <param name="cancellationToken">Ends the wait early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The OCR result if found, or null if timed out.</returns>
    public static OcrResult? Wait(
        WindowHandle window,
        OcrText textToFind,
        IOcrEngine engine,
        double timeoutSeconds = 0,
        AutoRect? subRect = null,
        double scale = 0,
        CaptureOptions captureOptions = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    )
    {
        return AutomationWait.WaitFor(
            timeoutSeconds,
            () =>
                Find(
                    window,
                    textToFind,
                    engine,
                    subRect,
                    scale,
                    captureOptions: captureOptions,
                    cancellationToken: cancellationToken
                ),
            cancellationToken
        );
    }

    /// <summary>
    /// Waits until the specified text appears in the screen area or the timeout elapses.
    /// </summary>
    public static OcrResult? Wait(
        AutoRect screenArea,
        OcrText textToFind,
        IOcrEngine engine,
        double timeoutSeconds = 0,
        double scale = 0,
        CancellationToken cancellationToken = default
    )
    {
        return AutomationWait.WaitFor(
            timeoutSeconds,
            () => Find(screenArea, textToFind, engine, scale, cancellationToken: cancellationToken),
            cancellationToken
        );
    }

    /// <summary>
    /// Finds all occurrences of text in the OCR output from a window.
    /// </summary>
    public static OcrResult[] FindAll(
        WindowHandle window,
        OcrText textToFind,
        IOcrEngine engine,
        AutoRect? subRect = null,
        double scale = 0,
        CaptureOptions captureOptions = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    )
    {
        var words = CaptureAndRecognize(
            () => ScreenCapture.CaptureWindow(window, subRect, captureOptions),
            engine,
            scale,
            cancellationToken
        );
        var result = OcrResult.FromWords(words, GetWindowCaptureOrigin(window, subRect));
        if (result == null)
            return [];

        return MatchTextAll(result, textToFind) ? [result] : [];
    }

    /// <summary>
    /// Finds all occurrences of text in the OCR output from a screen area.
    /// </summary>
    public static OcrResult[] FindAll(
        AutoRect screenArea,
        OcrText textToFind,
        IOcrEngine engine,
        double scale = 0,
        CancellationToken cancellationToken = default
    )
    {
        var words = CaptureAndRecognize(() => ScreenCapture.CaptureScreen(screenArea), engine, scale, cancellationToken);
        var result = OcrResult.FromWords(words, new AutoPoint(screenArea.Left, screenArea.Top));
        if (result == null)
            return [];

        return MatchTextAll(result, textToFind) ? [result] : [];
    }

    static OcrWord[] CaptureAndRecognize(
        Func<ImageData> capture,
        IOcrEngine engine,
        double scale,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pngData = ImageEncoder.EncodePng(capture());
        cancellationToken.ThrowIfCancellationRequested();
        var words = engine.Recognize(pngData, scale);
        cancellationToken.ThrowIfCancellationRequested();
        return words;
    }

    /// <summary>
    /// Resolves the screen-space origin of the capture region for a window.
    /// For a window capture the origin is the top-left of the client area in screen coordinates,
    /// offset by the optional sub-rectangle.
    /// </summary>
    static AutoPoint GetWindowCaptureOrigin(WindowHandle window, AutoRect? subRect)
    {
        var clientScreen = window.ClientRectInScreen;
        var originX = clientScreen.Left + (subRect?.Left ?? 0);
        var originY = clientScreen.Top + (subRect?.Top ?? 0);
        return new AutoPoint(originX, originY);
    }

    static bool MatchTextAll(OcrResult result, OcrText textToFind)
    {
        var haystack = result.TextForFind;
        if (ContainsText(haystack, textToFind.Text, 0))
            return true;

        foreach (var alt in textToFind.AlternativeTexts)
        {
            if (ContainsText(haystack, alt, 0))
                return true;
        }

        return false;
    }

    private static bool MatchText(OcrResult result, OcrText textToFind, int skip)
    {
        var haystack = result.TextForFind;
        if (ContainsText(haystack, textToFind.Text, skip))
            return true;

        foreach (var alt in textToFind.AlternativeTexts)
        {
            if (ContainsText(haystack, alt, skip))
                return true;
        }

        return false;
    }

    private static bool ContainsText(string haystack, string needle, int skip)
    {
        bool caseInsensitive = false;
        var search = needle;
        if (search.StartsWith("**i ", StringComparison.Ordinal))
        {
            caseInsensitive = true;
            search = search[4..];
        }

        var comparison = caseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        int found = 0;
        int startIndex = 0;
        while (startIndex < haystack.Length)
        {
            var idx = haystack.IndexOf(search, startIndex, comparison);
            if (idx < 0)
                break;

            if (found >= skip)
                return true;

            found++;
            startIndex = idx + search.Length;
        }

        return false;
    }
}
