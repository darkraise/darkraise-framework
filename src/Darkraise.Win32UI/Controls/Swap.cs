namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public enum SwapAnimation
{
    Fade,
    Scale,
    Rotate,
    Flip,
}

/// <summary>Chrome treatment for a standalone <see cref="Swap"/> used as a button.</summary>
public enum SwapVariant
{
    /// <summary>No border or fill at rest — a subtle hover wash only. The default; used when a Swap is
    /// hosted inside a <see cref="Toggle"/>, which supplies its own pill chrome.</summary>
    Default,

    /// <summary>A 1px border at rest, with a subtle hover wash.</summary>
    Outlined,

    /// <summary>A filled surface at rest that deepens on hover.</summary>
    Filled,
}

/// <summary>
/// Two-state visual swap — mirrors the web template's <c>&lt;Swap&gt;</c>. Overlays
/// <see cref="OnContent"/> and <see cref="OffContent"/> and transitions between them on
/// <see cref="IsOn"/> (crossfade by default, plus <see cref="SwapAnimation.Scale"/>,
/// <see cref="SwapAnimation.Rotate"/>, and <see cref="SwapAnimation.Flip"/>) about the control centre.
/// Clicking toggles the state and raises <see cref="IsOnChanged"/>.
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

    // Folded into the base activation contract (Task 4.4) — was a bespoke `keyCode is 0x0D or 0x20
    // → OnClick()` override that fired Space immediately on key-down. The base contract now arms
    // Space on key-down and fires on key-up (plus Esc-cancels-the-armed-press, which this control
    // never had before); Enter keeps firing on key-down, unchanged.
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    private Control? _on;
    private Control? _off;
    private bool _isOn;
    private float _t; // 0 = off shown, 1 = on shown
    private bool _initialized;

    public SwapAnimation Animation { get; set; } = SwapAnimation.Fade;

    private SwapVariant _variant = SwapVariant.Default;

    /// <summary>Chrome treatment (border/fill) for standalone use as a button. Default is chrome-less.</summary>
    public SwapVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            InvalidateBoxStyle();
            ApplyFaceTint(); // the Filled on-color glyph rule (below) depends on the variant too
        }
    }

    private ThemeColor _color = ThemeColor.Default;

    /// <summary>
    /// Semantic tint applied to BOTH the glyph faces and the Filled/Outlined chrome. Default (the
    /// default) leaves every existing recipe untouched — the muted/foreground hover ladder on the
    /// glyphs and the neutral Surface3/Border chrome.
    /// </summary>
    public ThemeColor Color
    {
        get => _color;
        set
        {
            if (_color == value)
                return;
            _color = value;
            InvalidateBoxStyle();
            ApplyFaceTint();
        }
    }

    private float? _durationMsOverride;

    /// <summary>
    /// Transition duration. Defaults live to the §7 state tempo
    /// (<see cref="Theming.ThemeTokens.MotionStateMs"/>, 150ms — actions.md Swap Motion) until a
    /// consumer sets it explicitly, which then wins. Zero (or no live scheduler) snaps instantly.
    /// </summary>
    public System.TimeSpan Duration
    {
        get => System.TimeSpan.FromMilliseconds(_durationMsOverride ?? ThemeTokens.MotionStateMs);
        set => _durationMsOverride = (float)value.TotalMilliseconds;
    }

    /// <summary>Raised when <see cref="IsOn"/> changes (including via a click).</summary>
    public event System.Action<bool>? IsOnChanged;

    public Control? OnContent
    {
        get => _on;
        set => SetContent(ref _on, value, ref _onTintManaged);
    }

    public Control? OffContent
    {
        get => _off;
        set => SetContent(ref _off, value, ref _offTintManaged);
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

    private bool _onTintManaged;
    private bool _offTintManaged;

    private void SetContent(ref Control? field, Control? value, ref bool tintManaged)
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
        // actions.md Swap States: icon faces rest ForegroundMuted and rise to Foreground on hover.
        // Only faces the caller left untinted are managed — an explicit Color/ColorOverride is the
        // caller's statement and is never overwritten.
        tintManaged = value is Icon { Color: ThemeColor.Default, ColorOverride: null };
        ApplyFaceTint();
        RequestHostLayout();
        Invalidate();
    }

    private void ApplyFaceTint()
    {
        // A Filled chrome tinted to Color is a SOLID fill in that color (see ComputeBoxStyle) — a
        // glyph tinted to the same Color would vanish into it, so it takes the ColorSet's Foreground
        // (the on-color) instead, via ColorOverride since "on-color" has no ThemeColor of its own.
        // Default/Outlined never solid-fill, so there the glyph wears Color directly. Muted/Subtle
        // have no ColorSet (single foreground tokens, no chrome ladder — see ResolveColorSet) and
        // fall to the same direct rule as Default/Outlined regardless of variant.
        Color? onColorForeground = _variant == SwapVariant.Filled && ResolveColorSet(_color) is { } set ? set.Foreground : null;
        var tint =
            _color != ThemeColor.Default ? _color
            : IsHovered ? ThemeColor.Default
            : ThemeColor.Muted;

        if (_onTintManaged && _on is Icon on)
        {
            on.Color = tint;
            on.ColorOverride = onColorForeground;
        }
        if (_offTintManaged && _off is Icon off)
        {
            off.Color = tint;
            off.ColorOverride = onColorForeground;
        }
    }

    private void SyncAnimation()
    {
        if (_initialized && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            TickScheduler = fs;
            TickScheduler.RegisterContinuous(this);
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
        float step = deltaMs / (float)System.Math.Max(1.0, MotionSettings.Clamp((float)Duration.TotalMilliseconds));
        if (System.MathF.Abs(target - _t) <= step)
        {
            _t = target;
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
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
        // Authored size, not Width/Height — ArrangeOverride overwrites those, and a Swap docked
        // Left/Right is stretched to the full cross axis, which would otherwise erase its square.
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(AuthoredWidth, AuthoredHeight);
        int w = 0,
            h = 0;
        MeasureContent(_on, available, ref w, ref h);
        MeasureContent(_off, available, ref w, ref h);
        // Outlined paints a 1px border that the renderer insets the content area by; reserve it so an
        // auto-sized glyph renders at the same size as the chrome-less Default/Filled variants.
        if (_variant == SwapVariant.Outlined)
        {
            w += 2;
            h += 2;
        }
        return new Layout.Size(HasExplicitWidth ? AuthoredWidth : w, HasExplicitHeight ? AuthoredHeight : h);
    }

    private static void MeasureContent(Control? c, Layout.Size available, ref int w, ref int h)
    {
        if (c is null)
            return;
        var s = c.Measure(available);
        w = System.Math.Max(w, s.Width);
        h = System.Math.Max(h, s.Height);
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // Filled rests on Surface3 (the variant's chrome, actions.md Swap variants table);
        // Default/Outlined rest transparent. Hover is one visible step above the actual host and
        // press one further (§3.1/§6), resolved via HostSurface — which for the Surface3 rest fill
        // caps at BorderHover-as-fill. The title-bar-caption case the old blanket Surface3 wash
        // protected now resolves through WindowTitleBar.ProvidedSurface.
        // Color != Default swaps the Filled ladder and the Outlined rest-border onto the ColorSet
        // (Base/Hover/Pressed) — only for the semantic colors that resolve to one (ResolveColorSet);
        // Muted/Subtle have no ColorSet, so the chrome falls back to its neutral rendering below.
        var colorSet = ResolveColorSet(_color);
        Color? background = _variant switch
        {
            SwapVariant.Filled => colorSet is { } set
                ? (
                    IsPressed ? set.Pressed
                    : IsHovered ? set.Hover
                    : set.Base
                )
            : IsPressed ? Tokens.PressStepFor(HostSurface, SurfaceLevel.Surface3)
            : IsHovered ? Tokens.HoverStepFor(HostSurface, SurfaceLevel.Surface3)
            : Tokens.Surface3,
            _ => IsPressed ? Tokens.PressStepFor(HostSurface)
            : IsHovered ? Tokens.HoverStepFor(HostSurface)
            : (Color?)null,
        };
        Color? border = _variant == SwapVariant.Outlined ? colorSet?.Base ?? Tokens.Border : null;

        return new BoxStyle
        {
            // A scaled/rotated face can sweep outside the box mid-transition, so contain the two
            // faces to the content box — ClipChildren can't, since the faces aren't children.
            ClipContent = true,
            Background = background,
            BorderColor = border,
            BorderWidth = border is null ? 0f : 1f,
            Radius = new CornerRadius(Tokens.RadiusButton),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        ApplyFaceTint();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        ApplyFaceTint();
        InvalidateBoxStyle();
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float eased = Ease(_t);
        RenderContent(ctx, contentArea, _off, ComputeVisual(isOn: false, eased));
        RenderContent(ctx, contentArea, _on, ComputeVisual(isOn: true, eased));
    }

    // The per-side visual for the current animation: opacity, X/Y scale, and rotation.
    private (float Opacity, float ScaleX, float ScaleY, float Rotate) ComputeVisual(bool isOn, float eased)
    {
        float a = isOn ? eased : 1f - eased; // how "shown" this side is (1 = fully this side)
        switch (Animation)
        {
            case SwapAnimation.Scale:
            {
                float s = MinScale + (1f - MinScale) * a;
                return (a, s, s, 0f);
            }
            case SwapAnimation.Rotate:
                return (a, 1f, 1f, (isOn ? -RotateDeg : RotateDeg) * (1f - a));
            case SwapAnimation.Flip:
                // 2D card flip: the leaving side squishes to a vertical line (scaleX 1→0) over the first
                // half, then the entering side un-squishes (0→1) — only one side is ever visible.
                if (isOn)
                    return _t > 0.5f ? (1f, 2f * (_t - 0.5f), 1f, 0f) : (0f, 1f, 1f, 0f);
                return _t < 0.5f ? (1f, 1f - 2f * _t, 1f, 0f) : (0f, 1f, 1f, 0f);
            default: // Fade
                return (a, 1f, 1f, 0f);
        }
    }

    // Render one content centred in the box at its own opacity + transform. Drawn via VisualTreeRenderer
    // because the contents aren't children.
    private void RenderContent(
        IDrawingContext ctx,
        Rectangle area,
        Control? content,
        (float Opacity, float ScaleX, float ScaleY, float Rotate) v
    )
    {
        if (content is null || v.Opacity <= 0.001f)
            return;
        content.IsVisualNode = true;
        content.OwnerWindow ??= OwnerWindow ?? FindOwnerWindow();

        var size = content.Measure(new Layout.Size(area.Width, area.Height));
        int cw = System.Math.Min(area.Width, System.Math.Max(1, size.Width));
        int ch = System.Math.Min(area.Height, System.Math.Max(1, size.Height));
        content.ArrangeOverride(new Rectangle(0, 0, cw, ch));

        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;

        bool layer = v.Opacity < 0.999f;
        if (layer)
            ctx.PushOpacity(System.Math.Clamp(v.Opacity, 0f, 1f));
        var st = ctx.SaveState(); // unwinds this face's transform before the next face renders
        // Position the content so its centre lands at the control centre, then scale/rotate ABOUT that
        // centre — pivoting on the WORLD point (TransformPoint), since a local-coordinate pivot drifts
        // once the control sits at a non-zero position (the post-multiply transform gotcha).
        ctx.Translate(cx - cw / 2f, cy - ch / 2f);
        if (v.ScaleX != 1f || v.ScaleY != 1f || v.Rotate != 0f)
        {
            var (px, py) = ctx.TransformPoint(cw / 2f, ch / 2f);
            ctx.Translate(-px, -py);
            if (v.Rotate != 0f)
                ctx.Rotate(v.Rotate);
            if (v.ScaleX != 1f || v.ScaleY != 1f)
                ctx.Scale(v.ScaleX, v.ScaleY);
            ctx.Translate(px, py);
        }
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
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        _on?.Dispose();
        _off?.Dispose();
        base.OnDisposing();
    }

    internal float ProgressForTest => _t;

    internal void SetIsOnForTest(bool on) => _isOn = on; // retarget without the snap so OnFrameTick eases

    internal void SetProgressForTest(float t) => _t = t;

    /// <summary>Test seam for paint step 4 — routed through the renderer's own content painter so the
    /// declared <see cref="BoxStyle.ClipContent"/> bracket applies exactly as it does in a real frame.</summary>
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle area) =>
        VisualTreeRenderer.PaintNodeContent(this, ctx, CurrentBoxStyle, area);
}
