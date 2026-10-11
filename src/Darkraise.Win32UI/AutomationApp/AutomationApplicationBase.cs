using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.AutomationApp.Collections;
using Darkraise.Win32UI.AutomationApp.Extensions;
using Darkraise.Win32UI.AutomationApp.Images;
using Darkraise.Win32UI.AutomationApp.Ocr;

namespace Darkraise.Win32UI.AutomationApp;

public abstract class AutomationApplicationBase(WindowHandle appWnd, InterruptionToken interruptionToken, string resolution = "")
{
    private int _defaultDiff = 20;
    protected abstract string AppName { get; }

    public WindowHandle AppWnd { get; protected set; } = appWnd;
    protected InterruptionToken Token { get; } = interruptionToken;
    protected virtual IImageMap Images => throw new NotImplementedException();
    protected virtual IResolutionMap<AutoRect> Rectangles => throw new NotImplementedException();
    protected virtual IResolutionMap<AutoPoint> Locations => throw new NotImplementedException();

    /// <summary>The OCR engine used when a call names none.</summary>
    protected OcrEngine DefaultEngine { get; set; } = OcrEngine.Default;
    protected OcrEngines? OcrEngines { get; set; }
    public string Resolution { get; } = resolution;

    protected void Wait(int milliseconds) => Token.Wait(milliseconds);

    public virtual void EnsureOpen(bool processStart = false) { }

    public virtual bool IsAppOpen() => !AppWnd.IsNull;

    public virtual bool HasAppIconOnWindow() => false;

    public virtual void ProcessAppStart() { }

    public void SetDefaultDiff(int diff) => _defaultDiff = diff;

    protected virtual ImageDefinition GetImage(string imageKey, int? diff = null)
    {
        var definedImage =
            Images[Resolution, imageKey, AppWnd.IsFullScreen]
            ?? throw new AutomationException($"Cannot find image {imageKey} in {AppName} images collection");

        if (diff == null)
            return definedImage;

        return new() { Image = definedImage.Image, Diff = diff.Value };
    }

    protected virtual ImageMatch? FindImage(string imageKey, string? rectKey = null, int timeout = 0, int? diff = null)
    {
        if (string.IsNullOrEmpty(rectKey))
            return AppWnd.FindImage(GetImage(imageKey, diff ?? _defaultDiff), Token, timeoutInMilliseconds: timeout);

        if (Rectangles.ContainsKey(Resolution, rectKey, AppWnd.IsFullScreen))
        {
            var rect = Rectangles[Resolution, rectKey, AppWnd.IsFullScreen];
            return AppWnd.FindImage(GetImage(imageKey, diff), Token, rect, timeoutInMilliseconds: timeout);
        }

        return AppWnd.FindImage(GetImage(imageKey), Token, timeoutInMilliseconds: timeout);
    }

    protected virtual ImageMatch? FindImage(string imageKey, AutoRect rect, int timeout = 0, int? diff = null)
    {
        return AppWnd.FindImage(GetImage(imageKey, diff ?? _defaultDiff), Token, rect, timeoutInMilliseconds: timeout);
    }

    protected virtual OcrResult? FindText(
        OcrText text,
        string? rectKey = null,
        int timeout = 0,
        OcrEngine? engine = null,
        int skip = 0
    )
    {
        if (string.IsNullOrEmpty(rectKey))
            return AppWnd.WaitForText(
                text,
                Token,
                timeoutInMilliseconds: timeout,
                engine: engine ?? DefaultEngine,
                engines: OcrEngines,
                skip: skip
            );

        if (Rectangles.ContainsKey(Resolution, rectKey, AppWnd.IsFullScreen))
            return AppWnd.WaitForText(
                text,
                Token,
                Rectangles[Resolution, rectKey, AppWnd.IsFullScreen],
                timeoutInMilliseconds: timeout,
                engine: engine ?? DefaultEngine,
                engines: OcrEngines,
                skip: skip
            );

        return AppWnd.WaitForText(
            text,
            Token,
            timeoutInMilliseconds: timeout,
            engine: engine ?? DefaultEngine,
            engines: OcrEngines,
            skip: skip
        );
    }

    protected virtual string? Recognize(string? rectKey = null, OcrEngine? engine = null)
    {
        if (string.IsNullOrEmpty(rectKey))
            return AppWnd.Recognize(engine ?? DefaultEngine, OcrEngines);

        if (Rectangles.ContainsKey(Resolution, rectKey, AppWnd.IsFullScreen))
            return AppWnd.Recognize(
                engine ?? DefaultEngine,
                OcrEngines,
                areaToDetect: Rectangles[Resolution, rectKey, AppWnd.IsFullScreen]
            );

        return AppWnd.Recognize(engine ?? DefaultEngine, OcrEngines);
    }

    protected virtual OcrResult? FindText(OcrText text, AutoRect rect, int timeout = 0, OcrEngine? engine = null)
    {
        return AppWnd.WaitForText(
            text,
            Token,
            rect,
            timeoutInMilliseconds: timeout,
            engine: engine ?? DefaultEngine,
            engines: OcrEngines
        );
    }

    protected virtual void Click(string locationKey)
    {
        if (Locations.ContainsKey(Resolution, locationKey, AppWnd.IsFullScreen))
            AppWnd.MouseClick(Locations[Resolution, locationKey, AppWnd.IsFullScreen]);
        else
            AppWnd.MouseClick(Locations[locationKey]);
    }

    public void SetDefaultEngine(OcrEngine engine) => DefaultEngine = engine;
}
