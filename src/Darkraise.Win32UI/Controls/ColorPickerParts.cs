namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Saturation/value square for <see cref="ColorPicker"/>. Paints the current hue behind a
/// white→transparent (horizontal) and transparent→black (vertical) gradient pair — the canonical
/// SV plane — with a draggable ring. X maps to saturation, Y (inverted) to value, both 0–100.
/// </summary>
public sealed class ColorSpectrum : Control
{
    private double _hue;
    private double _s;
    private double _v;

    public ColorSpectrum()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    /// <summary>Default square height (web: 10rem).</summary>
    public int SquareHeight { get; set; } = 160;

    public double Hue
    {
        get => _hue;
        set
        {
            if (_hue == value)
                return;
            _hue = value;
            Invalidate();
        }
    }

    public double Saturation
    {
        get => _s;
        set
        {
            value = System.Math.Clamp(value, 0, 100);
            if (_s == value)
                return;
            _s = value;
            Invalidate();
        }
    }

    public double Value
    {
        get => _v;
        set
        {
            value = System.Math.Clamp(value, 0, 100);
            if (_v == value)
                return;
            _v = value;
            Invalidate();
        }
    }

    /// <summary>Raised when a drag or key changes saturation/value (not on programmatic set).</summary>
    public event System.Action? Changed;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Color.Transparent,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float x = contentArea.X;
        float y = contentArea.Y;
        float w = contentArea.Width;
        float h = contentArea.Height;
        float r = Tokens.RadiusMd;

        // The three background layers (hue solid, white gradient, black gradient) used to each paint
        // as their own rounded fill, so each left its own antialiased edge; the black layer only
        // partially covers its own edge pixels and the saturated hue rimmed through at the bottom
        // corners, worse at larger radius. Clip ONCE to the rounded rect and paint the layers FLAT
        // inside it — a single AA edge (the clip's) instead of three mismatched ones, so nothing can
        // leak through. Balance the clip with ResetClip on every path, including an exception path.
        var hueColor = ColorMath.HueColor(_hue);
        ctx.SetClipRoundedRect(x, y, w, h, new CornerRadius(r));
        try
        {
            ctx.FillRectangle(x, y, w, h, hueColor);
            // White on the left fading to transparent on the right (saturation axis).
            // Qualified: the Control.CornerRadius property shadows the type name here.
            ctx.FillRoundedRectGradient(
                x,
                y,
                w,
                h,
                Graphics.CornerRadius.Zero,
                new LinearGradient(
                    (0f, 0.5f),
                    (1f, 0.5f),
                    new[] { new GradientStop(0f, Color.White), new GradientStop(1f, Color.White.WithAlpha(0)) }
                )
            );
            // Transparent at the top fading to black at the bottom (value axis).
            ctx.FillRoundedRectGradient(
                x,
                y,
                w,
                h,
                Graphics.CornerRadius.Zero,
                new LinearGradient(
                    (0.5f, 0f),
                    (0.5f, 1f),
                    new[] { new GradientStop(0f, Color.Black.WithAlpha(0)), new GradientStop(1f, Color.Black) }
                )
            );
        }
        finally
        {
            ctx.ResetClip();
        }

        // Pointer.
        float px = x + (float)(_s / 100.0) * w;
        float py = y + (float)(1.0 - _v / 100.0) * h;
        const float d = 14f;
        var fill = ColorMath.HsvToRgb(new Hsv(_hue, _s, _v));
        ctx.FillEllipse(px - d / 2f, py - d / 2f, d, d, fill);
        ctx.DrawEllipse(px - d / 2f, py - d / 2f, d, d, Color.White, 2f);
        ctx.DrawEllipse(px - d / 2f - 1f, py - d / 2f - 1f, d + 2f, d + 2f, Color.Black.WithAlpha(100), 1f);
    }

    public override Size MeasureOverride(Size available)
    {
        int w = HasExplicitWidth ? Width : (available.Width is > 0 and < int.MaxValue / 2 ? available.Width : 240);
        int h = HasExplicitHeight ? Height : SquareHeight;
        return new Size(w, h);
    }

    private void UpdateFromPoint(int localX, int localY)
    {
        // localX/localY are relative to the control; account for the box content inset.
        var area = ContentAreaForPointer();
        float w = System.Math.Max(1, area.Width);
        float h = System.Math.Max(1, area.Height);
        double s = System.Math.Clamp((localX - area.X) / w * 100.0, 0, 100);
        double v = System.Math.Clamp(100.0 - (localY - area.Y) / h * 100.0, 0, 100);
        if (s == _s && v == _v)
            return;
        _s = s;
        _v = v;
        Invalidate();
        Changed?.Invoke();
    }

    private Rectangle ContentAreaForPointer() => new(0, 0, Width, Height);

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
        {
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            UpdateFromPoint(x, y);
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            UpdateFromPoint(x, y);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left && IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (!Enabled)
            return false;
        double step = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0 ? 10 : 1; // VK_SHIFT
        switch (keyCode)
        {
            case 0x25: // VK_LEFT
                SetSv(_s - step, _v);
                return true;
            case 0x27: // VK_RIGHT
                SetSv(_s + step, _v);
                return true;
            case 0x26: // VK_UP
                SetSv(_s, _v + step);
                return true;
            case 0x28: // VK_DOWN
                SetSv(_s, _v - step);
                return true;
        }
        return false;
    }

    private void SetSv(double s, double v)
    {
        s = System.Math.Clamp(s, 0, 100);
        v = System.Math.Clamp(v, 0, 100);
        if (s == _s && v == _v)
            return;
        _s = s;
        _v = v;
        Invalidate();
        Changed?.Invoke();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle(); // focus ring lives in the cached BoxStyle
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }
}

/// <summary>
/// A clickable colour swatch — the current-colour trigger (rounded square) and the preset items.
/// Paints its colour as the background with a border; an active preset reads with a primary ring.
/// </summary>
public sealed class ColorSwatchButton : Control
{
    private Color _color;
    private bool _active;

    public ColorSwatchButton()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
        Focusable = true;
    }

    public int Diameter { get; set; } = 32;

    /// <summary>Corner radius override; null resolves to <c>Tokens.RadiusMd</c> (a property initializer cannot reach instance tokens).</summary>
    public int? Radius { get; set; }

    /// <summary>When true (preset items), the inactive border stays a thin subtle outline instead of the trigger border.</summary>
    public bool BorderlessWhenInactive { get; set; }

    public Color SwatchColor
    {
        get => _color;
        set
        {
            if (_color == value)
                return;
            _color = value;
            InvalidateBoxStyle();
        }
    }

    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value)
                return;
            _active = value;
            InvalidateBoxStyle();
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // In dark mode Border ≈ SurfaceOverlay (Δ≤4), so an outline that must stay visible on the
        // popover needs BorderHover there; light mode Border already contrasts with the overlay.
        var outline = IsNear(Tokens.Border, Tokens.SurfaceOverlay) ? Tokens.BorderHover : Tokens.Border;
        return new()
        {
            Background = _color,
            Radius = new CornerRadius(Radius ?? Tokens.RadiusMd),
            BorderColor = _active ? Tokens.Primary.Base : outline,
            BorderWidth = _active ? 2f : 1f,
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    private static bool IsNear(Color a, Color b) =>
        System.Math.Abs(a.R - b.R) <= 8 && System.Math.Abs(a.G - b.G) <= 8 && System.Math.Abs(a.B - b.B) <= 8;

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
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

    public override Size MeasureOverride(Size available) =>
        new(HasExplicitWidth ? Width : Diameter, HasExplicitHeight ? Height : Diameter);
}

/// <summary>
/// Horizontal hue strip for <see cref="ColorPicker"/> — a rainbow pill with a draggable ring.
/// X maps to hue 0–360.
/// </summary>
public sealed class HueSlider : Control
{
    private double _hue;

    public HueSlider()
    {
        UsesBoxModel = true;
        Focusable = true;
        // DR-50 (range-pickers.md states): the SV and hue thumbs show the HAND cursor —
        // SizeWE diverged from the rule the SV square already follows.
        Cursor = CursorType.Hand;
    }

    /// <summary>Control height; the strip is drawn 12px tall and centred so the 14px ring isn't clipped.</summary>
    public int Thickness { get; set; } = 14;

    public double Hue
    {
        get => _hue;
        set
        {
            value = ((value % 360) + 360) % 360;
            if (_hue == value)
                return;
            _hue = value;
            Invalidate();
        }
    }

    public event System.Action? Changed;

    protected override BoxStyle ComputeBoxStyle() =>
        new() { Background = Color.Transparent, FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    [ThemeExempt(
        "HSV hue-spectrum gradient stops — the six spectrum corners are constants of the color model, not themeable chrome"
    )]
    private static readonly GradientStop[] HueStops =
    [
        new(0f / 6f, new Color(255, 0, 0)),
        new(1f / 6f, new Color(255, 255, 0)),
        new(2f / 6f, new Color(0, 255, 0)),
        new(3f / 6f, new Color(0, 255, 255)),
        new(4f / 6f, new Color(0, 0, 255)),
        new(5f / 6f, new Color(255, 0, 255)),
        new(6f / 6f, new Color(255, 0, 0)),
    ];

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float x = contentArea.X;
        float w = contentArea.Width;
        const float stripH = 12f;
        float cy = contentArea.Y + contentArea.Height / 2f;
        float stripY = cy - stripH / 2f;

        ctx.FillRoundedRectGradient(
            x,
            stripY,
            w,
            stripH,
            new CornerRadius(stripH / 2f),
            new LinearGradient((0f, 0.5f), (1f, 0.5f), HueStops)
        );

        float px = x + (float)(_hue / 360.0) * w;
        const float d = 14f;
        ctx.FillEllipse(px - d / 2f, cy - d / 2f, d, d, ColorMath.HueColor(_hue));
        ctx.DrawEllipse(px - d / 2f, cy - d / 2f, d, d, Color.White, 2f);
        ctx.DrawEllipse(px - d / 2f - 1f, cy - d / 2f - 1f, d + 2f, d + 2f, Color.Black.WithAlpha(100), 1f);
    }

    public override Size MeasureOverride(Size available)
    {
        int w = HasExplicitWidth ? Width : (available.Width is > 0 and < int.MaxValue / 2 ? available.Width : 240);
        int h = HasExplicitHeight ? Height : Thickness;
        return new Size(w, h);
    }

    private void UpdateFromX(int localX)
    {
        float w = System.Math.Max(1, Width);
        double hue = System.Math.Clamp(localX / w * 360.0, 0, 360);
        if (hue == _hue)
            return;
        _hue = hue;
        Invalidate();
        Changed?.Invoke();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
        {
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            UpdateFromX(x);
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            UpdateFromX(x);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left && IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (!Enabled)
            return false;
        double step = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0 ? 10 : 1; // VK_SHIFT
        switch (keyCode)
        {
            case 0x25: // VK_LEFT
            case 0x28: // VK_DOWN
                SetHue(_hue - step);
                return true;
            case 0x27: // VK_RIGHT
            case 0x26: // VK_UP
                SetHue(_hue + step);
                return true;
        }
        return false;
    }

    private void SetHue(double hue)
    {
        hue = ((hue % 360) + 360) % 360;
        if (hue == _hue)
            return;
        _hue = hue;
        Invalidate();
        Changed?.Invoke();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle(); // focus ring lives in the cached BoxStyle
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }
}
