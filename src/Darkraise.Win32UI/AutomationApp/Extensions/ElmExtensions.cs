using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.AutomationApp.Images;
using Darkraise.Win32UI.AutomationApp.Ocr;

namespace Darkraise.Win32UI.AutomationApp.Extensions;

public static class ElmExtensions
{
    [RequiresUnreferencedCode(
        "Resolving the element's containing window marshals MSAA COM interfaces through the oleacc P/Invokes, which is not compatible with trimming."
    )]
    [RequiresDynamicCode(
        "Resolving the element's containing window relies on built-in COM interop, which is not supported with full ahead-of-time compilation."
    )]
    public static ImageMatch? FindImage(
        this UIElement clientArea,
        ImageDefinition imageDefinition,
        InterruptionToken interruptionToken,
        AutoRect? imageArea = null,
        int timeoutInMilliseconds = 0,
        bool throwIfNotFound = false
    )
    {
        var window = clientArea.WndContainer;
        var subRect = imageArea ?? clientArea.Rect;
        return ImageHelpers.FindImage(
            window,
            imageDefinition.Image,
            imageDefinition.Diff,
            interruptionToken,
            subRect,
            timeoutInMilliseconds,
            throwIfNotFound
        );
    }

    [RequiresUnreferencedCode(
        "Resolving the element's containing window marshals MSAA COM interfaces through the oleacc P/Invokes, which is not compatible with trimming."
    )]
    [RequiresDynamicCode(
        "Resolving the element's containing window relies on built-in COM interop, which is not supported with full ahead-of-time compilation."
    )]
    public static ImageMatch? FindOneOfImages(
        this UIElement clientArea,
        IEnumerable<(ImageDefinition ImageDef, AutoRect? ImageArea)> images,
        InterruptionToken interruptionToken,
        int timeoutInMilliseconds = 0
    )
    {
        var window = clientArea.WndContainer;
        var elementRect = clientArea.Rect;
        return ImageHelpers.FindOneOfImages(
            images.Select(image =>
                (window, (AutoRect?)(image.ImageArea ?? elementRect), image.ImageDef.Image, image.ImageDef.Diff)
            ),
            interruptionToken,
            timeoutInMilliseconds
        );
    }

    [RequiresUnreferencedCode(
        "Resolving the element's containing window marshals MSAA COM interfaces through the oleacc P/Invokes, which is not compatible with trimming."
    )]
    [RequiresDynamicCode(
        "Resolving the element's containing window relies on built-in COM interop, which is not supported with full ahead-of-time compilation."
    )]
    public static ImageMatch? FindOneOfImages(
        this UIElement clientArea,
        IEnumerable<ImageDefinition> images,
        InterruptionToken interruptionToken,
        AutoRect? imageArea = null,
        int timeoutInMilliseconds = 0
    )
    {
        var window = clientArea.WndContainer;
        var subRect = imageArea ?? clientArea.Rect;
        return ImageHelpers.FindOneOfImages(
            images.Select(image => (window, (AutoRect?)subRect, image.Image, image.Diff)),
            interruptionToken,
            timeoutInMilliseconds
        );
    }

    [RequiresUnreferencedCode(
        "Resolving the element's containing window marshals MSAA COM interfaces through the oleacc P/Invokes, which is not compatible with trimming."
    )]
    [RequiresDynamicCode(
        "Resolving the element's containing window relies on built-in COM interop, which is not supported with full ahead-of-time compilation."
    )]
    public static bool WaitForImageDisappear(
        this UIElement clientArea,
        ImageDefinition imageDefinition,
        InterruptionToken interruptionToken,
        AutoRect? imageArea = null,
        int timeoutInMilliseconds = 0
    )
    {
        var window = clientArea.WndContainer;
        var subRect = imageArea ?? clientArea.Rect;
        return ImageHelpers.WaitForImageDisappear(
            window,
            imageDefinition.Image,
            imageDefinition.Diff,
            interruptionToken,
            subRect,
            timeoutInMilliseconds
        );
    }

    [RequiresUnreferencedCode(
        "Resolving the element's containing window marshals MSAA COM interfaces through the oleacc P/Invokes, which is not compatible with trimming."
    )]
    [RequiresDynamicCode(
        "Resolving the element's containing window relies on built-in COM interop, which is not supported with full ahead-of-time compilation."
    )]
    public static OcrResult? FindText(
        this UIElement clientArea,
        OcrText text,
        InterruptionToken interruptionToken,
        AutoRect? area = null,
        OcrEngine? engine = null,
        OcrEngines? engines = null,
        bool caseInsensitive = false,
        int skip = 0,
        bool throwIfNotFound = false,
        params double[] scales
    )
    {
        var window = clientArea.WndContainer;
        var subRect = area ?? clientArea.Rect;
        return OcrHelpers.FindText(
            window,
            text,
            interruptionToken,
            engine,
            engines,
            subRect,
            caseInsensitive,
            skip,
            throwIfNotFound,
            scales
        );
    }
}
