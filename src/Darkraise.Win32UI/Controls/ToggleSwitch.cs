namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A toggle switch control — pill-shaped track with sliding circle thumb.
/// </summary>
public class ToggleSwitch : Control
{
    public ToggleSwitch() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

    private const int TrackWidth = 44;
    private const int TrackHeight = 24;
    private const int ThumbSize = 18;
    private const int ThumbMargin = 3;

    // Animation
    private double _thumbPosition; // 0.0 = off, 1.0 = on
    private bool _animating;
    private const int AnimTimerId = 60;
    private const double AnimSpeed = 0.15;

    private bool _isOn;
    private bool _initialized;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value) return;
            _isOn = value;

            if (_initialized)
            {
                // Interactive change — animate
                StartAnimation();
            }
            else
            {
                // Initial value — snap to position without animation
                _thumbPosition = value ? 1.0 : 0.0;
            }

            Toggled?.Invoke(value);
        }
    }

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        // Snap thumb to match initial state
        _thumbPosition = _isOn ? 1.0 : 0.0;
        _initialized = true;
    }

    public string? Label { get; set; }

    public event Action<bool>? Toggled;

    protected internal override void OnClick()
    {
        if (!Enabled) return;
        IsOn = !IsOn;
    }

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }
    protected internal override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }
    protected internal override void OnGotFocus() { base.OnGotFocus(); InvalidateBoxStyle(); }
    protected internal override void OnLostFocus() { base.OnLostFocus(); InvalidateBoxStyle(); }

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle
    {
        FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var ox = (float)contentArea.X;
        var oy = (float)contentArea.Y;

        // Track position (vertically centered)
        var trackY = oy + (h - TrackHeight) / 2f;

        // Track background
        var trackColor = _isOn
            ? Tokens.Primary.Base
            : (IsHovered ? Tokens.Surface3 : Tokens.Surface2);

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
            Renderer.DrawText(ctx, Label, labelColor,
                labelX, oy, w - TrackWidth - Tokens.SpacingSm, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal, hAlign: 0, vAlign: 1);
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Track position (vertically centered)
        var trackY = (h - TrackHeight) / 2f;

        // Track background
        var trackColor = _isOn
            ? Tokens.Primary.Base
            : (IsHovered ? Tokens.Surface3 : Tokens.Surface2);

        if (!Enabled)
            trackColor = Tokens.Surface2;

        e.Context.FillRoundedRect(0, trackY, TrackWidth, TrackHeight, TrackHeight / 2f, trackColor);

        // Focus ring (inset 1px to stay within clip bounds in retained mode)
        if (IsFocused)
            e.Context.DrawRoundedRect(1, trackY + 1, TrackWidth - 2, TrackHeight - 2,
                TrackHeight / 2f - 1, Tokens.Primary.Base, 2f);

        // Thumb position (animated)
        var thumbOffX = ThumbMargin;
        var thumbOnX = TrackWidth - ThumbSize - ThumbMargin;
        var thumbX = thumbOffX + (float)_thumbPosition * (thumbOnX - thumbOffX);
        var thumbY = trackY + ThumbMargin;

        // Thumb color
        var thumbColor = _isOn ? Tokens.Primary.Foreground : Tokens.Foreground;
        if (!Enabled)
            thumbColor = Tokens.ForegroundSubtle;

        e.Context.FillEllipse(thumbX, thumbY, ThumbSize, ThumbSize, thumbColor);

        // Label text (to the right of the track)
        if (!string.IsNullOrEmpty(Label))
        {
            var labelX = TrackWidth + Tokens.SpacingSm;
            var labelColor = Enabled ? Tokens.Foreground : Tokens.ForegroundSubtle;
            Renderer.DrawText(e.Context, Label, labelColor,
                labelX, 0, w - labelX, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal, hAlign: 0, vAlign: 1);
        }
    }

    public override Size MeasureOverride(Size available)
    {
        var h = HasExplicitHeight ? Height : TrackHeight;
        if (string.IsNullOrEmpty(Label))
            return new Size(HasExplicitWidth ? Width : TrackWidth, h);

        var labelW = (int)(Label.Length * Tokens.FontSizeMd * 0.6f);
        return new Size(HasExplicitWidth ? Width : TrackWidth + 8 + labelW, h);
    }

    // ── Animation ──

    private void StartAnimation()
    {
        if (!_animating && Handle != IntPtr.Zero)
        {
            _animating = true;
            NativeMethods.SetTimer(Handle, AnimTimerId, 8, IntPtr.Zero); // ~120fps
        }
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Core.NativeConstants.WM_TIMER && (int)wParam == AnimTimerId)
        {
            var target = _isOn ? 1.0 : 0.0;
            _thumbPosition += (target - _thumbPosition) * AnimSpeed;

            if (Math.Abs(target - _thumbPosition) < 0.01)
            {
                _thumbPosition = target;
                _animating = false;
                NativeMethods.KillTimer(Handle, AnimTimerId);
            }

            Invalidate();
            return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }
}
