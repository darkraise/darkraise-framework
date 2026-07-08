namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A toggle switch control — pill-shaped track with sliding circle thumb.
/// </summary>
public class ToggleSwitch : Control, IFrameTickable
{
    public ToggleSwitch()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private const int TrackWidth = 44;
    private const int TrackHeight = 24;
    private const int ThumbSize = 18;
    private const int ThumbMargin = 3;

    // Animation
    private double _thumbPosition; // 0.0 = off, 1.0 = on
    private bool _animating;
    private const int AnimTimerId = 60;
    private const double AnimSpeed = 0.15;
    private Graphics.FrameScheduler? _registeredScheduler;

    private bool _isOn;
    private bool _initialized;

    // Interaction is restricted to the switch graphic (the left TrackWidth column) so a stretched
    // control or its trailing label no longer toggles when clicked anywhere on the row. _pressInSwitch
    // gates the click; _overSwitch drives the hover fill and cursor.
    private bool _pressInSwitch;
    private bool _overSwitch;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
                return;
            _isOn = value;

            if (_initialized)
                StartAnimation();
            else
                _thumbPosition = value ? 1.0 : 0.0;

            IsOnChanged?.Invoke(value);
            Invalidate();
        }
    }

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        _thumbPosition = _isOn ? 1.0 : 0.0;
        _initialized = true;
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (!_initialized)
        {
            _thumbPosition = _isOn ? 1.0 : 0.0;
            _initialized = true;
        }
    }

    public string? Label { get; set; }

    public event Action<bool>? IsOnChanged;

    // The switch graphic occupies the left TrackWidth column at the content origin (no border/padding,
    // so a control-local x maps straight through). Only this column is interactive.
    private bool InSwitchArea(int x) => x >= 0 && x < TrackWidth;

    protected internal override void OnClick()
    {
        if (!Enabled || !_pressInSwitch)
            return;
        IsOn = !IsOn;
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left)
            _pressInSwitch = InSwitchArea(x);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool over = InSwitchArea(x);
        Cursor = over ? CursorType.Hand : CursorType.Arrow;
        if (over != _overSwitch)
        {
            _overSwitch = over;
            InvalidateBoxStyle();
            Invalidate();
        }
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_overSwitch)
        {
            _overSwitch = false;
            Invalidate();
        }
        InvalidateBoxStyle();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var ox = (float)contentArea.X;
        var oy = (float)contentArea.Y;

        // Track position (vertically centered)
        var trackY = oy + (h - TrackHeight) / 2f;

        // Track background — hover lifts only when the pointer is over the switch column.
        var trackColor = _isOn ? Tokens.Primary.Base : (_overSwitch ? Tokens.Surface3 : Tokens.Surface2);

        if (!Enabled)
            trackColor = Tokens.Surface2;

        ctx.FillRoundedRect(ox, trackY, TrackWidth, TrackHeight, TrackHeight / 2f, trackColor);

        // Thumb position (animated)
        var thumbOffX = ThumbMargin;
        var thumbOnX = TrackWidth - ThumbSize - ThumbMargin;
        var thumbX = ox + thumbOffX + (float)_thumbPosition * (thumbOnX - thumbOffX);
        var thumbY = trackY + ThumbMargin;

        // Thumb color
        var thumbColor = _isOn ? Tokens.Primary.Foreground : Tokens.Foreground;
        if (!Enabled)
            thumbColor = Tokens.ForegroundSubtle;

        ctx.FillEllipse(thumbX, thumbY, ThumbSize, ThumbSize, thumbColor);

        // Label text (to the right of the track)
        if (!string.IsNullOrEmpty(Label))
        {
            var labelX = ox + TrackWidth + Tokens.SpacingSm;
            var labelColor = Enabled ? Tokens.Foreground : Tokens.ForegroundSubtle;
            Renderer.DrawText(
                ctx,
                Label,
                labelColor,
                labelX,
                oy,
                w - TrackWidth - Tokens.SpacingSm,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    public override Size MeasureOverride(Size available)
    {
        var h = HasExplicitHeight ? Height : Tokens.ControlHeight;
        if (string.IsNullOrEmpty(Label))
            return new Size(HasExplicitWidth ? Width : TrackWidth, h);

        var labelW = (int)Renderer.MeasureText(Label, Tokens.FontSizeMd).Width;
        return new Size(HasExplicitWidth ? Width : TrackWidth + 8 + labelW, h);
    }

    // ── Animation ──

    private void StartAnimation()
    {
        if (_animating)
            return;

        if (IsVisualNode && OwnerWindow?.FrameScheduler is { } scheduler)
        {
            _animating = true;
            _registeredScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
        else if (!IsVisualNode && Handle != IntPtr.Zero)
        {
            _animating = true;
            NativeMethods.SetTimer(Handle, AnimTimerId, 8, IntPtr.Zero);
        }
        else
        {
            // No frame source — e.g. popover-hosted content whose subtree has
            // no OwnerWindow. Snap to the target instead of latching
            // _animating with nothing to tick it, which froze the thumb at
            // its old position for every toggle after the first.
            _thumbPosition = _isOn ? 1.0 : 0.0;
        }
    }

    private void StopAnimation()
    {
        _registeredScheduler?.UnregisterContinuous(this);
        _registeredScheduler = null;

        if (_animating && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, AnimTimerId);

        _animating = false;
    }

    private void TickAnimation()
    {
        var target = _isOn ? 1.0 : 0.0;
        _thumbPosition += (target - _thumbPosition) * AnimSpeed;

        if (Math.Abs(target - _thumbPosition) < 0.01)
        {
            _thumbPosition = target;
            StopAnimation();
        }

        Invalidate();
    }

    void IFrameTickable.OnFrameTick(float deltaMs) => TickAnimation();

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Core.NativeConstants.WM_TIMER && (int)wParam == AnimTimerId)
        {
            TickAnimation();
            return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    protected override void OnDisposing()
    {
        StopAnimation();
        base.OnDisposing();
    }
}
