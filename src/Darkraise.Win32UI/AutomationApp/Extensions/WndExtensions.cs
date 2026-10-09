using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.AutomationApp.Images;
using Darkraise.Win32UI.AutomationApp.Ocr;

namespace Darkraise.Win32UI.AutomationApp.Extensions;

public static class WndExtensions
{
    public static ImageMatch? FindImage(
        this WindowHandle window,
        ImageDefinition imageDefinition,
        InterruptionToken interruptionToken,
        AutoRect? imageArea = null,
        int timeoutInMilliseconds = 0,
        bool throwIfNotFound = false
    )
    {
        return ImageHelpers.FindImage(
            window,
            imageDefinition.Image,
            imageDefinition.Diff,
            interruptionToken,
            imageArea,
            timeoutInMilliseconds,
            throwIfNotFound
        );
    }

    public static ImageMatch? FindOneOfImages(
        this WindowHandle window,
        IEnumerable<(ImageDefinition ImageDef, AutoRect? ImageArea)> images,
        InterruptionToken interruptionToken,
        int timeoutInMilliseconds = 0
    )
    {
        return ImageHelpers.FindOneOfImages(
            images.Select(image => (window, image.ImageArea, image.ImageDef.Image, image.ImageDef.Diff)),
            interruptionToken,
            timeoutInMilliseconds
        );
    }

    public static ImageMatch? FindOneOfImages(
        this WindowHandle window,
        IEnumerable<ImageDefinition> images,
        InterruptionToken interruptionToken,
        AutoRect? imageArea = null,
        int timeoutInMilliseconds = 0
    )
    {
        return ImageHelpers.FindOneOfImages(
            images.Select(image => (window, imageArea, image.Image, image.Diff)),
            interruptionToken,
            timeoutInMilliseconds
        );
    }

    public static bool WaitForImageDisappear(
        this WindowHandle window,
        ImageDefinition imageDefinition,
        InterruptionToken interruptionToken,
        AutoRect? imageArea = null,
        int timeoutInMilliseconds = 0
    )
    {
        return ImageHelpers.WaitForImageDisappear(
            window,
            imageDefinition.Image,
            imageDefinition.Diff,
            interruptionToken,
            imageArea,
            timeoutInMilliseconds
        );
    }

    public static OcrResult? FindText(
        this WindowHandle window,
        OcrText text,
        InterruptionToken interruptionToken,
        AutoRect? area = null,
        OcrEngine? engine = OcrEngine.Tesseract,
        OcrEngines? engines = null,
        bool caseInsensitive = false,
        int skip = 0,
        bool throwIfNotFound = false,
        params double[] scales
    )
    {
        return OcrHelpers.FindText(
            window,
            text,
            interruptionToken,
            engine,
            engines,
            area,
            caseInsensitive,
            skip,
            throwIfNotFound,
            scales
        );
    }

    public static OcrResult? WaitForText(
        this WindowHandle window,
        OcrText text,
        InterruptionToken interruptionToken,
        AutoRect? area = null,
        int timeoutInMilliseconds = 0,
        OcrEngine? engine = OcrEngine.Tesseract,
        OcrEngines? engines = null,
        bool caseInsensitive = false,
        int skip = 0,
        params double[] scales
    )
    {
        return OcrHelpers.FindText(
            window,
            text,
            interruptionToken,
            timeoutInMilliseconds,
            engine,
            engines,
            area,
            caseInsensitive,
            skip,
            scales
        );
    }

    public static string? Recognize(
        this WindowHandle window,
        OcrEngine engine = OcrEngine.Tesseract,
        OcrEngines? engines = null,
        double scale = 0.0,
        AutoRect? areaToDetect = null,
        bool resultAsSingleLine = true
    )
    {
        return OcrHelpers.Recognize(window, engine, engines, areaToDetect, scale, resultAsSingleLine);
    }

    public static void MouseClick(this WindowHandle window, AutoPoint location)
    {
        Mouse.Click(window, location.X, location.Y);
    }
}
