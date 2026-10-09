using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.AutomationApp.Ocr;

public static class OcrHelpers
{
    private static readonly double[] DefaultScales = [1, 2, 3];
    private static readonly char[] TrimChars = ['\r', '\n', ' ', '\t'];

    public static OcrResult? FindText(
        WindowHandle window,
        OcrText textToFind,
        InterruptionToken interruptionToken,
        IOcrEngine? engine = null,
        AutoRect? subRect = null,
        int skip = 0,
        double scale = 0,
        bool throwIfNotFound = false
    )
    {
        if (engine == null)
        {
            if (throwIfNotFound)
                throw new AutomationException($"Text [{textToFind}] not found - no OCR engine provided");
            return null;
        }

        var result = OcrFinder.Find(window, textToFind, engine, subRect, scale, skip);
        if (result == null && throwIfNotFound)
            throw new AutomationException($"Text [{textToFind}] not found");
        return result;
    }

    public static OcrResult? FindText(
        WindowHandle window,
        OcrText textToFind,
        InterruptionToken interruptionToken,
        IOcrEngine? engine = null,
        AutoRect? subRect = null,
        int skip = 0,
        bool throwIfNotFound = false,
        params double[] scales
    )
    {
        if (engine == null)
        {
            if (throwIfNotFound)
                throw new AutomationException($"Text [{textToFind}] not found - no OCR engine provided");
            return null;
        }

        OcrResult? result = null;
        foreach (var scale in scales)
        {
            interruptionToken.WaitForCancelOrPause();
            result = OcrFinder.Find(window, textToFind, engine, subRect, scale, skip);
            if (result != null)
                break;
        }

        if (result == null && throwIfNotFound)
            throw new AutomationException($"Text [{textToFind}] not found");
        return result;
    }

    public static OcrResult? FindText(
        WindowHandle window,
        OcrText text,
        InterruptionToken interruptionToken,
        OcrEngine? engineType = null,
        OcrEngines? engines = null,
        AutoRect? subRect = null,
        bool caseInsensitive = false,
        int skip = 0,
        bool throwIfNotFound = false,
        params double[] scales
    )
    {
        var textToFind = caseInsensitive ? text.ToCaseInsensitive() : text;
        var engine = GetEngine(engineType, engines);
        if (scales.Length == 0)
            return FindText(window, textToFind, interruptionToken, engine, subRect, skip, scale: 0.0, throwIfNotFound);
        return FindText(window, textToFind, interruptionToken, engine, subRect, skip, throwIfNotFound, scales);
    }

    public static OcrResult? FindText(
        WindowHandle window,
        OcrText text,
        InterruptionToken interruptionToken,
        OcrEngine? engineType = null,
        OcrEngines? engines = null,
        AutoRect? subRect = null,
        bool caseInsensitive = false,
        int skip = 0,
        bool throwIfNotFound = false
    ) =>
        FindText(
            window,
            text,
            interruptionToken,
            engineType,
            engines,
            subRect,
            caseInsensitive,
            skip,
            throwIfNotFound,
            DefaultScales
        );

    public static OcrResult? FindText(
        WindowHandle window,
        OcrText text,
        InterruptionToken interruptionToken,
        int timeoutInMilliseconds = 0,
        OcrEngine? engineType = null,
        OcrEngines? engines = null,
        AutoRect? subRect = null,
        bool caseInsensitive = false,
        int skip = 0,
        params double[] scales
    )
    {
        OcrResult? result;
        var sleepPeriod = InterruptionToken.GetSleepPeriod(timeoutInMilliseconds);
        double elapsed = 0;
        do
        {
            interruptionToken.WaitForCancelOrPause();
            result = FindText(
                window,
                text,
                interruptionToken,
                engineType,
                engines,
                subRect,
                caseInsensitive,
                skip,
                throwIfNotFound: false,
                scales
            );
            if (result != null)
                break;

            if (timeoutInMilliseconds <= 0)
                break;

            interruptionToken.Wait(sleepPeriod);
            elapsed += sleepPeriod;
        } while (result == null && !interruptionToken.IsCancellationRequested && elapsed < timeoutInMilliseconds);

        return result;
    }

    public static OcrResult? FindText(
        WindowHandle window,
        OcrText text,
        InterruptionToken interruptionToken,
        int timeoutInMilliseconds = 0,
        OcrEngine? engineType = null,
        OcrEngines? engines = null,
        AutoRect? subRect = null,
        bool caseInsensitive = false,
        int skip = 0
    ) =>
        FindText(
            window,
            text,
            interruptionToken,
            timeoutInMilliseconds,
            engineType,
            engines,
            subRect,
            caseInsensitive,
            skip,
            DefaultScales
        );

    public static List<OcrResult> FindAllTexts(
        WindowHandle window,
        OcrText text,
        InterruptionToken interruptionToken,
        int timeoutPerFind = 0,
        OcrEngine? engineType = null,
        OcrEngines? engines = null,
        AutoRect? subRect = null
    )
    {
        List<OcrResult> results = [];
        do
        {
            interruptionToken.WaitForCancelOrPause();
            var foundOcr = FindText(
                window,
                text,
                interruptionToken,
                timeoutPerFind,
                engineType,
                engines,
                subRect,
                skip: results.Count
            );
            if (foundOcr != null)
                results.Add(foundOcr);
            else
                break;
        } while (!interruptionToken.IsCancellationRequested);

        return results;
    }

    public static int CountText(
        WindowHandle window,
        OcrText text,
        InterruptionToken interruptionToken,
        int timeoutPerFind = 0,
        OcrEngine? engineType = null,
        OcrEngines? engines = null,
        AutoRect? subRect = null
    ) => FindAllTexts(window, text, interruptionToken, timeoutPerFind, engineType, engines, subRect).Count;

    public static string? Recognize(
        WindowHandle window,
        OcrEngine engineType = OcrEngine.Default,
        OcrEngines? engines = null,
        AutoRect? subRect = null,
        double scale = 2.0,
        bool resultAsSingleLine = true
    )
    {
        var engine = GetEngine(engineType, engines);
        if (engine == null)
            return null;

        var result = OcrFinder.Recognize(window, engine, subRect, scale);
        if (result == null)
            return null;

        return resultAsSingleLine ? result.TextForFind.Trim(TrimChars) : result.Text.Trim(TrimChars);
    }

    private static IOcrEngine? GetEngine(OcrEngine? engineType, OcrEngines? engines)
    {
        if (engines == null)
            return null;

        return engineType switch
        {
            OcrEngine.Tesseract => engines.Tesseract,
            OcrEngine.Microsoft => engines.Microsoft,
            OcrEngine.AzureOcr => engines.Azure,
            _ => engines.Tesseract,
        };
    }
}
