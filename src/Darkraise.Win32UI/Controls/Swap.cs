namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public enum SwapAnimation
{
    Fade,
    Scale,
    Rotate,
}

/// <summary>
/// Two-state visual swap — mirrors the web template's <c>&lt;Swap&gt;</c>. Overlays
/// <see cref="OnContent"/> and <see cref="OffContent"/> and transitions between them on
/// <see cref="IsOn"/> (crossfade by default, plus <see cref="SwapAnimation.Scale"/> and
/// <see cref="SwapAnimation.Rotate"/>). Clicking toggles the state and raises <see cref="IsOnChanged"/>.
/// Handy for theme-mode toggles (sun/moon) and play/pause buttons.
/// </summary>
/// <remarks>
/// The two contents are managed as non-child visual nodes (not in the hit-test tree), so a click lands
/// on the Swap itself rather than being swallowed by the inner icon/label — and each can be rendered with
/// its own opacity and transform, which a single shared child effect could not do.
/// </remarks>
public class Swap : Control, IFrameTickable
{
    private const float RotateDeg = 45f;
    private const float MinScale = 0.4f;

    public Swap()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
        Focusable = true;
    }

    private Control? _on;
    private Control? _off;
    private bool _isOn;
    private float _t; // 0 = off shown, 1 = on shown
    private bool _initialized;
    private FrameScheduler? _scheduler;

    public SwapAnimation Animation { get; set; } = SwapAnimation.Fade;

    /// <summary>Transition duration. Zero (or no live scheduler) snaps instantly.</summary>
    public System.TimeSpan Duration { get; set; } = System.TimeSpan.FromMilliseconds(200);

    /// <summary>Raised when <see cref="IsOn"/> changes (including via a click).</summary>
    public event System.Action<bool>? IsOnChanged;

    public Control? OnContent
    {
        get => _on;
        set => SetContent(ref _on, value);
    }

    public Control? OffContent
    {
        get => _off;
        set => SetContent(ref _off, value);
    }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
                return;
            _isOn = value;
            IsOnChanged?.Invoke(value);
            SyncAnimation();
        }
    }

    private void SetContent(ref Control? field, Control? value)
    {
        if (ReferenceEquals(field, value))
            return;
        field?.Dispose();
        field = value;
        if (value is not null)
        {
            value.IsVisualNode = true;
            value.IsHitTestVisible = false; // clicks must reach the Swap, not the inner content
            value.Visible = true;
            value.OwnerWindow = OwnerWindow ?? FindOwnerWindow();
            if (value is ContainerControl cc)
                ContainerControl.PropagateVisualMode(cc);
        }
        RequestHostLayout();
        Invalidate();
    }

    private void SyncAnimation()
    {
        if (_initialized && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            _scheduler = fs;
            _scheduler.RegisterContinuous(this);
        }
        else
        {
            _t = _isOn ? 1f : 0f;
        }
        Invalidate();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        float target = _isOn ? 1f : 0f;
        float step = deltaMs / (float)System.Math.Max(1.0, Duration.TotalMilliseconds);
        if (System.MathF.Abs(target - _t) <= step)
        {
            _t = target;
            _scheduler?.UnregisterContinuous(this);
            _scheduler = null;
            Invalidate(); // ensure the settled frame paints even if this was the last continuous tick
        }
        else
        {
            _t += System.MathF.Sign(target - _t) * step;
        }
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (!_initialized)
        {
            _t = _isOn ? 1f : 0f; // the first frame isn't animated
            _initialized = true;
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(Width, Height);
        int w = 0,
            h = 0;
        MeasureContent(_on, available, ref w, ref h);
        MeasureContent(_off, available, ref w, ref h);
        return new Layout.Size(HasExplicitWidth ? Width : w, HasExplicitHeight ? Height : h);
    }

    private static void MeasureContent(Control? c, Layout.Size available, ref int w, ref int h)
    {
        if (c is null)
            return;
        var s = c.MeasureOverride(available);
        w = System.Math.Max(w, s.Width);
        h = System.Math.Max(h, s.Height);
    }

    protected override BoxStyle ComputeBoxStyle() => new() { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float eased = Ease(_t);
        RenderContent(ctx, contentArea, _off, 1f - eased, isOn: false);
        RenderContent(ctx, contentArea, _on, eased, isOn: true);
    }

    // Render one content centred in the box at its own opacity, with the per-animation transform
    // (the inactive side is scaled down or rotated away). Drawn via VisualTreeRenderer because the
    // contents aren't children.
    private void RenderContent(IDrawingContext ctx, Rectangle area, Control? content, float activeness, bool isOn)
    {
        if (content is null || activeness <= 0.001f)
            return;
        content.IsVisualNode = true;
        content.OwnerWindow ??= OwnerWindow ?? FindOwnerWindow();

        var size = content.MeasureOverride(new Layout.Size(area.Width, area.Height));
        int cw = System.Math.Min(area.Width, System.Math.Max(1, size.Width));
        int ch = System.Math.Min(area.Height, System.Math.Max(1, size.Height));
        content.ArrangeOverride(new Rectangle(0, 0, cw, ch));

        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;

        bool layer = activeness < 0.999f;
        if (layer)
            ctx.PushOpacity(System.Math.Clamp(activeness, 0f, 1f));
        var st = ctx.SaveState();
        ctx.SetClip(area.X, area.Y, area.Width, area.Height); // contain a rotated/oversized content to the box
        ctx.Translate(cx, cy);
        if (Animation == SwapAnimation.Scale)
        {
            float s = MinScale + (1f - MinScale) * activeness;
            ctx.Scale(s, s);
        }
        else if (Animation == SwapAnimation.Rotate)
        {
            ctx.Rotate((isOn ? -RotateDeg : RotateDeg) * (1f - activeness));
        }
        ctx.Translate(-cw / 2f, -ch / 2f);
        VisualTreeRenderer.Render(content, ctx, cw, ch);
        ctx.RestoreState(st);
        if (layer)
            ctx.PopOpacity();
    }

    private static float Ease(float t) => t * t * (3f - 2f * t); // smoothstep

    protected internal override void OnClick()
    {
        base.OnClick();
        IsOn = !_isOn;
    }

    protected internal override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (keyCode is 0x0D or 0x20) // Enter / Space activate the swap, like a button
            OnClick();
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

    protected override void OnDisposing()
    {
        _scheduler?.UnregisterContinuous(this);
        _scheduler = null;
        _on?.Dispose();
        _off?.Dispose();
        base.OnDisposing();
    }

    internal float ProgressForTest => _t;

    internal void SetIsOnForTest(bool on) => _isOn = on; // retarget without the snap so OnFrameTick eases

    internal void SetProgressForTest(float t) => _t = t;

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle area) => OnPaintContent(ctx, area);
}
