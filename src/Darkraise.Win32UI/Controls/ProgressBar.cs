namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class ProgressBar : Control
{
    private double _value;
    private bool _isIndeterminate;
    private float _animOffset;

    private const int AnimTimerId = 1;
    private const int DefaultHeight = 8;
    // ~0.012 fraction per 16 ms tick → full sweep in ~83 ticks (~1.3 s)
    private const float AnimStep = 0.012f;

    public double Value
    {
        get => _value;
        set { _value = Math.Clamp(value, Min, Max); Invalidate(); }
    }

    public double Min { get; set; }
    public double Max { get; set; } = 100;

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        set
        {
            _isIndeterminate = value;
            if (Handle != IntPtr.Zero)
            {
                if (_isIndeterminate)
                    StartAnimTimer();
                else
                    StopAnimTimer();
            }
            Invalidate();
        }
    }

    protected override void OnHandleCreated()
    {
        if (_isIndeterminate)
            StartAnimTimer();
    }

    protected override void OnHandleDestroyed()
    {
        StopAnimTimer();
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var w = (float)e.ClipBounds.Width;
        var h = (float)e.ClipBounds.Height;
        var radius = Tokens.RadiusSm;

        // Track background
        e.Context.FillRoundedRect(0, 0, w, h, radius, Tokens.Surface2);

        // Shared clip path for filling within rounded track
        using var clipPath = e.Context.CreatePath();
        clipPath.AddRoundedRect(0, 0, w, h, radius);

        if (_isIndeterminate)
        {
            var segW = w * 0.3f;
            // _animOffset runs 0..1: maps segment leading edge from -segW to +w
            var segX = _animOffset * (w + segW) - segW;

            var saved = e.Context.SaveState();
            e.Context.SetClipPath(clipPath);
            e.Context.FillRoundedRect(segX, 0, segW, h, radius, Tokens.Primary.Base);
            e.Context.RestoreState(saved);
        }
        else
        {
            var range = Max - Min;
            if (range > 0)
            {
                var fraction = (float)((Value - Min) / range);
                var fillW = w * fraction;
                if (fillW > 0)
                {
                    var saved = e.Context.SaveState();
                    e.Context.SetClipPath(clipPath);
                    e.Context.FillRoundedRect(0, 0, fillW, h, radius, Tokens.Primary.Base);
                    e.Context.RestoreState(saved);
                }
            }
        }
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_TIMER && (int)wParam == AnimTimerId)
        {
            _animOffset += AnimStep;
            if (_animOffset > 1f)
                _animOffset = 0f;
            Invalidate();
            return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    public override Size MeasureOverride(Size available)
    {
        var w = Width > 0 ? Width : available.Width;
        var h = Height > 0 ? Height : DefaultHeight;
        return new Size(w, h);
    }

    private void StartAnimTimer() =>
        NativeMethods.SetTimer(Handle, (IntPtr)AnimTimerId, 16, IntPtr.Zero);

    private void StopAnimTimer() =>
        NativeMethods.KillTimer(Handle, (IntPtr)AnimTimerId);
}
