using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>Finds text on the screen, in a window or in a picture through an <see cref="IOcrEngine"/>.</summary>
/// <remarks>
/// <para>
/// What is found is the place of the text itself, not of everything that was read: <see cref="OcrResult.Rect"/> goes around
/// the words that match. Several places are counted in reading order, top to bottom and from left to right in a row.
/// <see cref="OcrText"/> says how texts are compared.
/// </para>
/// <para>
/// With scale 0 a search reads the picture at the engine's best scale and, while the text is not found, at its other
/// <see cref="IOcrEngine.AutomaticScales"/>. A window or screen area that gives no picture holds no text; an engine that
/// cannot read throws an <see cref="AutomationException"/>.
/// </para>
/// </remarks>
public static class OcrFinder
{
    /// <summary>Finds a text in a picture.</summary>
    /// <param name="image">The picture to look in.</param>
    /// <param name="textToFind">The text to look for.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="scale">How much the picture is enlarged before it is read; 0 tries the engine's own scales.</param>
    /// <param name="skip">How many places are passed over: 0 finds the first, 1 the second.</param>
    /// <param name="screenOrigin">The picture's top left corner on the screen, for <see cref="OcrResult.ScreenRect"/>.</param>
    /// <param name="cancellationToken">Ends the search early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The words that match and their place, or null when the text is not there.</returns>
    /// <exception cref="ArgumentException">The text is empty or, as a regular expression, malformed.</exception>
    /// <exception cref="AutomationException">The engine cannot read; the message says why.</exception>
    /// <exception cref="System.Text.RegularExpressions.RegexMatchTimeoutException">
    /// The regular expression took longer than a second.
    /// </exception>
    public static OcrResult? Find(
        ImageData image,
        OcrText textToFind,
        IOcrEngine engine,
        double scale = 0,
        int skip = 0,
        AutoPoint screenOrigin = default,
        CancellationToken cancellationToken = default
    ) => FindOne(() => (image, screenOrigin), textToFind, engine, scale, skip, cancellationToken);

    /// <summary>Finds a text in a window's client area.</summary>
    /// <param name="window">The window to look in.</param>
    /// <param name="textToFind">The text to look for.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="subRect">The part of the client area to look in; all of it when null.</param>
    /// <param name="scale">How much the picture is enlarged before it is read; 0 tries the engine's own scales.</param>
    /// <param name="skip">How many places are passed over: 0 finds the first, 1 the second.</param>
    /// <param name="captureOptions">How the window's picture is taken.</param>
    /// <param name="cancellationToken">Ends the search early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The words that match and their place, or null when the text is not there.</returns>
    public static OcrResult? Find(
        WindowHandle window,
        OcrText textToFind,
        IOcrEngine engine,
        AutoRect? subRect = null,
        double scale = 0,
        int skip = 0,
        CaptureOptions captureOptions = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    ) => FindOne(() => Capture(window, subRect, captureOptions), textToFind, engine, scale, skip, cancellationToken);

    /// <summary>Finds a text in an area of the screen.</summary>
    /// <param name="screenArea">The area to look in, in screen pixels.</param>
    /// <param name="textToFind">The text to look for.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="scale">How much the picture is enlarged before it is read; 0 tries the engine's own scales.</param>
    /// <param name="skip">How many places are passed over: 0 finds the first, 1 the second.</param>
    /// <param name="cancellationToken">Ends the search early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The words that match and their place, or null when the text is not there.</returns>
    public static OcrResult? Find(
        AutoRect screenArea,
        OcrText textToFind,
        IOcrEngine engine,
        double scale = 0,
        int skip = 0,
        CancellationToken cancellationToken = default
    ) => FindOne(() => Capture(screenArea), textToFind, engine, scale, skip, cancellationToken);

    /// <summary>Finds every place of a text in a picture.</summary>
    /// <param name="image">The picture to look in.</param>
    /// <param name="textToFind">The text to look for.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="scale">
    /// How much the picture is enlarged before it is read; 0 takes the first of the engine's own scales that finds the text.
    /// </param>
    /// <param name="screenOrigin">The picture's top left corner on the screen, for <see cref="OcrResult.ScreenRect"/>.</param>
    /// <param name="cancellationToken">Ends the search early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>One result for each place, in reading order; none when the text is not there.</returns>
    public static OcrResult[] FindAll(
        ImageData image,
        OcrText textToFind,
        IOcrEngine engine,
        double scale = 0,
        AutoPoint screenOrigin = default,
        CancellationToken cancellationToken = default
    ) => Search(() => (image, screenOrigin), new OcrMatcher(textToFind), engine, scale, 1, cancellationToken);

    /// <summary>Finds every place of a text in a window's client area.</summary>
    /// <param name="window">The window to look in.</param>
    /// <param name="textToFind">The text to look for.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="subRect">The part of the client area to look in; all of it when null.</param>
    /// <param name="scale">
    /// How much the picture is enlarged before it is read; 0 takes the first of the engine's own scales that finds the text.
    /// </param>
    /// <param name="captureOptions">How the window's picture is taken.</param>
    /// <param name="cancellationToken">Ends the search early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>One result for each place, in reading order; none when the text is not there.</returns>
    public static OcrResult[] FindAll(
        WindowHandle window,
        OcrText textToFind,
        IOcrEngine engine,
        AutoRect? subRect = null,
        double scale = 0,
        CaptureOptions captureOptions = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    ) => Search(() => Capture(window, subRect, captureOptions), new OcrMatcher(textToFind), engine, scale, 1, cancellationToken);

    /// <summary>Finds every place of a text in an area of the screen.</summary>
    /// <param name="screenArea">The area to look in, in screen pixels.</param>
    /// <param name="textToFind">The text to look for.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="scale">
    /// How much the picture is enlarged before it is read; 0 takes the first of the engine's own scales that finds the text.
    /// </param>
    /// <param name="cancellationToken">Ends the search early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>One result for each place, in reading order; none when the text is not there.</returns>
    public static OcrResult[] FindAll(
        AutoRect screenArea,
        OcrText textToFind,
        IOcrEngine engine,
        double scale = 0,
        CancellationToken cancellationToken = default
    ) => Search(() => Capture(screenArea), new OcrMatcher(textToFind), engine, scale, 1, cancellationToken);

    /// <summary>Reads everything in a window's client area.</summary>
    /// <param name="window">The window to read.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="subRect">The part of the client area to read; all of it when null.</param>
    /// <param name="scale">How much the picture is enlarged before it is read; 0 lets the engine choose.</param>
    /// <param name="captureOptions">How the window's picture is taken.</param>
    /// <param name="cancellationToken">Ends the call early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>All the words, or null when there is no text.</returns>
    public static OcrResult? Recognize(
        WindowHandle window,
        IOcrEngine engine,
        AutoRect? subRect = null,
        double scale = 0,
        CaptureOptions captureOptions = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    ) => Read(() => Capture(window, subRect, captureOptions), engine, scale, cancellationToken);

    /// <summary>Reads everything in an area of the screen.</summary>
    /// <param name="screenArea">The area to read, in screen pixels.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="scale">How much the picture is enlarged before it is read; 0 lets the engine choose.</param>
    /// <param name="cancellationToken">Ends the call early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>All the words, or null when there is no text.</returns>
    public static OcrResult? Recognize(
        AutoRect screenArea,
        IOcrEngine engine,
        double scale = 0,
        CancellationToken cancellationToken = default
    ) => Read(() => Capture(screenArea), engine, scale, cancellationToken);

    /// <summary>Waits until a text appears in a window. A picture that did not change is not read again.</summary>
    /// <param name="window">The window to look in.</param>
    /// <param name="textToFind">The text to look for.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="timeoutSeconds">How long to wait; 0 takes the default of <see cref="AutomationSettings.Wait"/>.</param>
    /// <param name="subRect">The part of the client area to look in; all of it when null.</param>
    /// <param name="scale">How much the picture is enlarged before it is read; 0 tries the engine's own scales.</param>
    /// <param name="captureOptions">How the window's picture is taken.</param>
    /// <param name="cancellationToken">Ends the wait early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The words that match and their place, or null when the time ran out.</returns>
    public static OcrResult? Wait(
        WindowHandle window,
        OcrText textToFind,
        IOcrEngine engine,
        double timeoutSeconds = 0,
        AutoRect? subRect = null,
        double scale = 0,
        CaptureOptions captureOptions = CaptureOptions.Default,
        CancellationToken cancellationToken = default
    ) => WaitFor(timeoutSeconds, () => Capture(window, subRect, captureOptions), textToFind, engine, scale, cancellationToken);

    /// <summary>Waits until a text appears in an area of the screen. A picture that did not change is not read again.</summary>
    /// <param name="screenArea">The area to look in, in screen pixels.</param>
    /// <param name="textToFind">The text to look for.</param>
    /// <param name="engine">The engine that reads the picture.</param>
    /// <param name="timeoutSeconds">How long to wait; 0 takes the default of <see cref="AutomationSettings.Wait"/>.</param>
    /// <param name="scale">How much the picture is enlarged before it is read; 0 tries the engine's own scales.</param>
    /// <param name="cancellationToken">Ends the wait early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The words that match and their place, or null when the time ran out.</returns>
    public static OcrResult? Wait(
        AutoRect screenArea,
        OcrText textToFind,
        IOcrEngine engine,
        double timeoutSeconds = 0,
        double scale = 0,
        CancellationToken cancellationToken = default
    ) => WaitFor(timeoutSeconds, () => Capture(screenArea), textToFind, engine, scale, cancellationToken);

    /// <summary>The wait behind both <c>Wait</c> methods, over any source of pictures.</summary>
    internal static OcrResult? WaitFor(
        double timeoutSeconds,
        Func<(ImageData Image, AutoPoint Origin)> capture,
        OcrText textToFind,
        IOcrEngine engine,
        double scale,
        CancellationToken cancellationToken
    )
    {
        var matcher = new OcrMatcher(textToFind);
        ImageData? last = null;
        return AutomationWait.WaitFor(
            timeoutSeconds,
            () =>
            {
                var (image, origin) = capture();
                if (last is not null && last.Width == image.Width && last.Pixels.AsSpan().SequenceEqual(image.Pixels))
                    return null;
                last = image;
                return Search(() => (image, origin), matcher, engine, scale, 1, cancellationToken).FirstOrDefault();
            },
            cancellationToken
        );
    }

    private static OcrResult? FindOne(
        Func<(ImageData Image, AutoPoint Origin)> capture,
        OcrText textToFind,
        IOcrEngine engine,
        double scale,
        int skip,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        var found = Search(capture, new OcrMatcher(textToFind), engine, scale, skip + 1, cancellationToken);
        return found.Length > skip ? found[skip] : null;
    }

    // The places read at the first scale that shows at least as many of them as wanted.
    private static OcrResult[] Search(
        Func<(ImageData Image, AutoPoint Origin)> capture,
        OcrMatcher matcher,
        IOcrEngine engine,
        double scale,
        int wanted,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (image, origin) = capture();
        if (image.Pixels.Length == 0)
            return [];

        foreach (var each in scale == 0 ? engine.AutomaticScales(image.Width, image.Height) : [scale])
        {
            cancellationToken.ThrowIfCancellationRequested();
            var words = engine.Recognize(image, each, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var found = matcher.FindAll(words, origin, cancellationToken);
            if (found.Length >= wanted)
                return found;
        }
        return [];
    }

    private static OcrResult? Read(
        Func<(ImageData Image, AutoPoint Origin)> capture,
        IOcrEngine engine,
        double scale,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (image, origin) = capture();
        if (image.Pixels.Length == 0)
            return null;
        cancellationToken.ThrowIfCancellationRequested();
        var words = engine.Recognize(image, scale, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return OcrResult.FromWords(words, origin);
    }

    private static (ImageData Image, AutoPoint Origin) Capture(AutoRect screenArea) =>
        (ScreenCapture.CaptureScreen(screenArea), screenArea.Location);

    private static (ImageData Image, AutoPoint Origin) Capture(WindowHandle window, AutoRect? subRect, CaptureOptions options)
    {
        var image = ScreenCapture.CaptureWindow(window, subRect, options);
        var client = window.ClientRectInScreen;
        return (image, new AutoPoint(client.Left + (subRect?.Left ?? 0), client.Top + (subRect?.Top ?? 0)));
    }
}
