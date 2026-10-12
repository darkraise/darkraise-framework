using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.AutomationHelper.Models;

public class ImageSearchConfig : DarkraisePropertyChangedBase
{
    int _tolerance;
    CaptureOptions _captureOptions = CaptureOptions.Default;
    bool _useSubRect;
    int _subRectLeft;
    int _subRectTop;
    int _subRectWidth;
    int _subRectHeight;
    double _waitTimeout = 5.0;
    bool _failOnNotFound = true;

    public event Action? Changed;

    public int Tolerance
    {
        get => _tolerance;
        set
        {
            if (Set(ref _tolerance, value))
                Changed?.Invoke();
        }
    }

    public CaptureOptions CaptureOptions
    {
        get => _captureOptions;
        set
        {
            if (Set(ref _captureOptions, value))
                Changed?.Invoke();
        }
    }

    public bool UseSubRect
    {
        get => _useSubRect;
        set
        {
            if (Set(ref _useSubRect, value))
                Changed?.Invoke();
        }
    }

    public int SubRectLeft
    {
        get => _subRectLeft;
        set
        {
            if (Set(ref _subRectLeft, value))
                Changed?.Invoke();
        }
    }

    public int SubRectTop
    {
        get => _subRectTop;
        set
        {
            if (Set(ref _subRectTop, value))
                Changed?.Invoke();
        }
    }

    public int SubRectWidth
    {
        get => _subRectWidth;
        set
        {
            if (Set(ref _subRectWidth, value))
                Changed?.Invoke();
        }
    }

    public int SubRectHeight
    {
        get => _subRectHeight;
        set
        {
            if (Set(ref _subRectHeight, value))
                Changed?.Invoke();
        }
    }

    public double WaitTimeout
    {
        get => _waitTimeout;
        set
        {
            if (Set(ref _waitTimeout, value))
                Changed?.Invoke();
        }
    }

    public bool FailOnNotFound
    {
        get => _failOnNotFound;
        set
        {
            if (Set(ref _failOnNotFound, value))
                Changed?.Invoke();
        }
    }

    public AutoRect? GetSubRect() =>
        _useSubRect ? AutoRect.FromXYWH(_subRectLeft, _subRectTop, _subRectWidth, _subRectHeight) : null;
}
