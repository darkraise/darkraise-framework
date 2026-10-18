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
        var natural = InflateByBoxInsets(new Size(240, SquareHeight));
        int w = HasExplicitWidth
            ? AuthoredWidth
            : (available.Width is > 0 and < int.MaxValue / 2 ? available.Width : natural.Width);
        int h = HasExplicitHeight ? AuthoredHeight : natural.Height;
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

    private Rectangle ContentAreaForPointer() => LocalContentBox();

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
        double step = InputState.IsKeyDown(0x10) ? 10 : 1; // VK_SHIFT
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

    /// <summary>
    /// Paint a transparency checkerboard behind the swatch colour so a translucent colour (the alpha
    /// picker) reads correctly. Off by default: the opaque swatch and preset items keep their exact
    /// solid-fill box rendering.
    /// </summary>
    public bool ShowCheckerboard { get; set; }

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
        // A swatch the colour of its host is only its outline, and a disabled picker dims it twice (the picker's
        // 60% opacity over the swatch's own disabled paint), which washes even BorderHover into the host. That
        // outline escalates to ForegroundSubtle, the hairline floor Divider's overlay stroke uses.
        var hostFill = Tokens.FillOf(HostSurface) ?? Tokens.SurfaceBase;
        var outline =
            IsNear(_color, hostFill) ? Tokens.ForegroundSubtle
            : IsNear(Tokens.Border, Tokens.SurfaceOverlay) ? Tokens.BorderHover
            : Tokens.Border;
        return new()
        {
            // With the checkerboard on, the (translucent) colour is painted in OnPaintContent OVER the
            // board, so the box carries only the border here — a box background would occlude the board.
            Background = ShowCheckerboard ? null : _color,
            Radius = new CornerRadius(Radius ?? Tokens.RadiusMd),
            BorderColor = _active ? Tokens.Primary.Base : outline,
            BorderWidth = _active ? 2f : 1f,
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (!ShowCheckerboard)
            return;
        // Clip to the swatch's rounded shape, lay the checkerboard, then the translucent colour on top.
        float r = Radius ?? Tokens.RadiusMd;
        ctx.SetClipRoundedRect(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, new CornerRadius(r));
        try
        {
            ColorCheckerboard.Draw(ctx, contentArea, Tokens);
            ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, _color);
        }
        finally
        {
            ctx.ResetClip();
        }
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
        new(HasExplicitWidth ? AuthoredWidth : Diameter, HasExplicitHeight ? AuthoredHeight : Diameter);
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
        var natural = InflateByBoxInsets(new Size(240, Thickness));
        int w = HasExplicitWidth
            ? AuthoredWidth
            : (available.Width is > 0 and < int.MaxValue / 2 ? available.Width : natural.Width);
        int h = HasExplicitHeight ? AuthoredHeight : natural.Height;
        return new Size(w, h);
    }

    private void UpdateFromX(int localX)
    {
        var area = LocalContentBox();
        float w = System.Math.Max(1, area.Width);
        double hue = System.Math.Clamp((localX - area.X) / w * 360.0, 0, 360);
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
        double step = InputState.IsKeyDown(0x10) ? 10 : 1; // VK_SHIFT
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

/// <summary>
/// The transparency checkerboard shared by <see cref="ColorPicker"/>'s alpha surfaces — the same recipe
/// <see cref="ImageView"/> uses (12px cells alternating <c>Surface1</c>/<c>Surface3</c>) so a translucent
/// colour reads over a familiar backdrop. Callers clip to their own shape first; this fills flat cells
/// inside that clip.
/// </summary>
internal static class ColorCheckerboard
{
    public static void Draw(IDrawingContext ctx, Rectangle area, ThemeTokens tokens)
    {
        const int cell = 12;
        var baseCell = tokens.Surface1;
        var altCell = tokens.Surface3;
        ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, baseCell);
        int cols = (area.Width + cell - 1) / cell;
        int rows = (area.Height + cell - 1) / cell;
        for (int row = 0; row < rows; row++)
        {
            for (int col = 0; col < cols; col++)
            {
                if (((row + col) & 1) == 0)
                    continue;
                float cx = area.X + col * cell;
                float cy = area.Y + row * cell;
                float cw = System.MathF.Min(cell, area.X + area.Width - cx);
                float ch = System.MathF.Min(cell, area.Y + area.Height - cy);
                ctx.FillRectangle(cx, cy, cw, ch, altCell);
            }
        }
    }
}

/// <summary>
/// Horizontal alpha (opacity) strip for <see cref="ColorPicker"/> — a transparency checkerboard under a
/// transparent→opaque gradient of the current hue, with a draggable ring. X maps to alpha 0–255. Modelled
/// on <see cref="HueSlider"/> (same capsule track, drag, and arrow-key shape).
/// </summary>
public sealed class AlphaSlider : Control
{
    private double _hue;
    private byte _alpha = 255;

    public AlphaSlider()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    /// <summary>Control height; the strip is drawn 12px tall and centred so the 14px ring isn't clipped.</summary>
    public int Thickness { get; set; } = 14;

    /// <summary>The hue whose transparent→opaque ramp the track shows (0–360). Set by the owning picker.</summary>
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

    /// <summary>The selected alpha byte: 0 fully transparent → 255 fully opaque.</summary>
    public byte Alpha
    {
        get => _alpha;
        set
        {
            if (_alpha == value)
                return;
            _alpha = value;
            Invalidate();
        }
    }

    /// <summary>Raised when a drag or key changes the alpha (not on programmatic set).</summary>
    public event System.Action? Changed;

    protected override BoxStyle ComputeBoxStyle() =>
        new() { Background = Color.Transparent, FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float x = contentArea.X;
        float w = contentArea.Width;
        const float stripH = 12f;
        float cy = contentArea.Y + contentArea.Height / 2f;
        float stripY = cy - stripH / 2f;

        // Clip ONCE to the capsule so both the checkerboard cells and the gradient stay inside the pill
        // (mirrors ColorSpectrum's single-AA-edge clip). Balance with ResetClip on every path.
        var hue = ColorMath.HueColor(_hue);
        ctx.SetClipRoundedRect(x, stripY, w, stripH, new CornerRadius(stripH / 2f));
        try
        {
            ColorCheckerboard.Draw(ctx, new Rectangle((int)x, (int)stripY, (int)w, (int)stripH), Tokens);
            // Qualified: the Control.CornerRadius property shadows the type name here.
            ctx.FillRoundedRectGradient(
                x,
                stripY,
                w,
                stripH,
                Graphics.CornerRadius.Zero,
                new LinearGradient(
                    (0f, 0.5f),
                    (1f, 0.5f),
                    new[] { new GradientStop(0f, hue.WithAlpha(0)), new GradientStop(1f, hue) }
                )
            );
        }
        finally
        {
            ctx.ResetClip();
        }

        float px = x + (float)(_alpha / 255.0) * w;
        const float d = 14f;
        ctx.FillEllipse(px - d / 2f, cy - d / 2f, d, d, hue);
        ctx.DrawEllipse(px - d / 2f, cy - d / 2f, d, d, Color.White, 2f);
        ctx.DrawEllipse(px - d / 2f - 1f, cy - d / 2f - 1f, d + 2f, d + 2f, Color.Black.WithAlpha(100), 1f);
    }

    public override Size MeasureOverride(Size available)
    {
        var natural = InflateByBoxInsets(new Size(240, Thickness));
        int w = HasExplicitWidth
            ? AuthoredWidth
            : (available.Width is > 0 and < int.MaxValue / 2 ? available.Width : natural.Width);
        int h = HasExplicitHeight ? AuthoredHeight : natural.Height;
        return new Size(w, h);
    }

    private void UpdateFromX(int localX)
    {
        var area = LocalContentBox();
        float w = System.Math.Max(1, area.Width);
        SetAlpha((localX - area.X) / w * 255.0);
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
        double step = InputState.IsKeyDown(0x10) ? 10 : 1; // VK_SHIFT
        switch (keyCode)
        {
            case 0x25: // VK_LEFT
            case 0x28: // VK_DOWN
                SetAlpha(_alpha - step);
                return true;
            case 0x27: // VK_RIGHT
            case 0x26: // VK_UP
                SetAlpha(_alpha + step);
                return true;
        }
        return false;
    }

    private void SetAlpha(double alpha)
    {
        byte a = (byte)System.Math.Clamp(System.Math.Round(alpha), 0, 255);
        if (a == _alpha)
            return;
        _alpha = a;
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
