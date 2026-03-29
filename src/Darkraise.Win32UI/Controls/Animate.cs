namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Wraps a single child control and applies visual animation via GDI+ transforms during OnPaint.
/// Since every control is a real HWND, transform-based animation is limited:
/// <list type="bullet">
///   <item><term>Spin</term><description>Rotates the child's icon rendering (works when child is an <see cref="Icon"/>)</description></item>
///   <item><term>Bounce</term><description>Moves the child Y position up/down via MoveWindow on timer tick</description></item>
///   <item><term>Pulse</term><description>Overlays a semi-transparent background that fades in/out</description></item>
///   <item><term>Ping</term><description>Draws a growing, fading circle overlay from center</description></item>
/// </list>
/// </summary>
public class Animate : ContainerControl
{
    public Animate() { UsesBoxModel = true; }

    private const int AnimTimerId = 50;
    private const float FrameInterval = 16f; // ~60 fps
    private float _progress; // 0.0 to 1.0, cycles continuously
    private bool _timerRunning;
    private int _childBaseY;

    public AnimationType Type { get; set; } = AnimationType.Spin;
    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(1);

    private bool _isActive = true;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            if (value) StartTimer();
            else StopTimer();
            Invalidate();
        }
    }

    public Control? Child
    {
        get => Children.Count > 0 ? Children[0] : null;
        set
        {
            while (Children.Count > 0) Remove(Children[0]);
            if (value is not null) Add(value);
        }
    }

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();

        if (Child is not null)
            _childBaseY = Child.Y;

        if (_isActive)
            StartTimer();
    }

    protected override void OnHandleDestroyed()
    {
        StopTimer();
        base.OnHandleDestroyed();
    }

    // ── Box model ──

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        PaintAnimationOverlay(ctx, contentArea.Width, contentArea.Height);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Paint background first
        e.Context.FillRectangle(0, 0, w, h, Tokens.Background);

        PaintAnimationOverlay(e.Context, w, h);
    }

    private void PaintAnimationOverlay(IDrawingContext ctx, int w, int h)
    {
        if (Child is Icon icon && Type == AnimationType.Spin && _isActive)
        {
            // For Spin with an Icon child: we paint the icon ourselves with rotation
            // and hide the child HWND during animation
            PaintRotatedIcon(ctx, icon, w, h);
            return;
        }

        // For Pulse and Ping: paint overlay effects on top of the child
        if (!_isActive) return;

        switch (Type)
        {
            case AnimationType.Pulse:
                // Overlay with varying alpha — sine wave modulation
                var alpha = (byte)(128 * (0.5 + 0.5 * Math.Sin(_progress * Math.PI * 2)));
                var overlay = new Color(Tokens.Surface2.R, Tokens.Surface2.G, Tokens.Surface2.B, alpha);
                float pulseRadius = Child is Panel p ? p.CornerRadius : 0f;
                if (pulseRadius > 0)
                    ctx.FillRoundedRect(0, 0, w, h, pulseRadius, overlay);
                else
                    ctx.FillRectangle(0, 0, w, h, overlay);
                break;

            case AnimationType.Ping:
                // Growing circle from center that fades out
                var scale = 0.5f + _progress * 0.5f;
                var pingAlpha = (byte)(200 * (1 - _progress));
                var pingColor = new Color(Tokens.Primary.Base.R, Tokens.Primary.Base.G, Tokens.Primary.Base.B, pingAlpha);
                var size = (float)Math.Min(w, h) * scale;
                ctx.FillEllipse((w - size) / 2f, (h - size) / 2f, size, size, pingColor);
                break;
        }
    }

    private void PaintRotatedIcon(IDrawingContext ctx, Icon icon, int w, int h)
    {
        var pathData = IconData.GetPathData(icon.Kind);
        if (pathData is null) return;

        var color = ResolveColor(icon.Color);
        float iconSize = icon.IconSize;
        float iconScale = iconSize / 24f;
        float cx = w / 2f;
        float cy = h / 2f;
        float angle = _progress * 360f;

        var state = ctx.SaveState();

        // Translate to center, rotate, translate back, then position the icon
        ctx.Translate(cx, cy);
        ctx.Rotate(angle);
        ctx.Translate(-iconSize / 2f, -iconSize / 2f);
        ctx.Scale(iconScale, iconScale);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData);
        ctx.StrokePath(path, color, icon.StrokeThickness / iconScale,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_TIMER && (int)wParam == AnimTimerId)
        {
            AdvanceAnimation();
            return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    private void AdvanceAnimation()
    {
        float step = FrameInterval / (float)Duration.TotalMilliseconds;
        _progress += step;
        if (_progress >= 1f)
            _progress -= 1f;

        if (Type == AnimationType.Bounce && Child is not null)
        {
            // Sine wave offset — max 6px bounce
            int offsetY = (int)(Math.Sin(_progress * Math.PI * 2) * -6);
            Child.ArrangeOverride(new Rectangle(
                Child.X, _childBaseY + offsetY,
                Child.Width, Child.Height));
        }

        if (Type == AnimationType.Spin && Child is Icon icon)
        {
            // Hide the child HWND during spin — we paint the icon ourselves
            if (icon.Visible)
                icon.Visible = false;
        }

        Invalidate();
    }

    private void StartTimer()
    {
        if (_timerRunning || Handle == IntPtr.Zero) return;
        NativeMethods.SetTimer(Handle, (IntPtr)AnimTimerId, (uint)FrameInterval, IntPtr.Zero);
        _timerRunning = true;
    }

    private void StopTimer()
    {
        if (!_timerRunning || Handle == IntPtr.Zero) return;
        NativeMethods.KillTimer(Handle, (IntPtr)AnimTimerId);
        _timerRunning = false;

        // Restore child visibility if spin was hiding it
        if (Type == AnimationType.Spin && Child is Icon icon && !icon.Visible)
            icon.Visible = true;
    }

    public override Size MeasureOverride(Size available)
    {
        if (Child is not null)
            return Child.MeasureOverride(available);

        return base.MeasureOverride(available);
    }
}
