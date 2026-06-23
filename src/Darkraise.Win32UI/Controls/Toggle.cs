namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Single on/off button (different shape than <see cref="ToggleSwitch"/>
/// which is the iOS-style slider). Mirrors the web template's
/// <c>&lt;Toggle&gt;</c> — button-shaped pill that highlights when
/// pressed. Typical use: text-formatting toolbars (B / I / U).
/// </summary>
public class Toggle : Control
{
    public Toggle()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    public string Text { get; set; } = "";

    /// <summary>Optional icon. With no <see cref="Text"/> the toggle renders as a square icon button.</summary>
    public IconKind? Icon { get; set; }

    /// <summary>Icon edge length in pixels.</summary>
    public float IconSize { get; set; } = 16f;

    private bool _isOn;
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
                return;
            _isOn = value;
            Toggled?.Invoke(value);
            InvalidateBoxStyle();
        }
    }

    public event System.Action<bool>? Toggled;

    protected override BoxStyle ComputeBoxStyle()
    {
        return new BoxStyle
        {
            Background = IsOn ? Tokens.Primary.Base : (IsHovered ? Tokens.Surface2 : Color.Transparent),
            BorderColor = IsOn ? null : Tokens.Border,
            BorderWidth = IsOn ? 0f : 1f,
            Radius = new CornerRadius(Tokens.RadiusButton),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var fg = IsOn ? Tokens.Primary.Foreground : Tokens.Foreground;
        bool hasText = !string.IsNullOrEmpty(Text);

        // Icon-only: a square icon toggle, glyph centred.
        if (Icon is { } iconOnly && !hasText)
        {
            float ix = contentArea.X + (contentArea.Width - IconSize) / 2f;
            float iy = contentArea.Y + (contentArea.Height - IconSize) / 2f;
            IconPainter.Stroke(ctx, iconOnly, ix, iy, IconSize, fg);
            return;
        }

        if (!hasText)
            return;

        // Text, optionally with a leading icon.
        float textX = contentArea.X;
        int hAlign = 1; // centred when text-only (unchanged from the original)
        if (Icon is { } icon)
        {
            float iy = contentArea.Y + (contentArea.Height - IconSize) / 2f;
            IconPainter.Stroke(ctx, icon, contentArea.X + 8, iy, IconSize, fg);
            textX = contentArea.X + 8 + IconSize + 6;
            hAlign = 0;
        }
        ctx.DrawText(
            Text,
            Tokens.FontFamily,
            Tokens.FontSizeSm,
            fontStyle: 1,
            fg,
            textX,
            contentArea.Y,
            Icon is null ? contentArea.Width : contentArea.Right - textX,
            contentArea.Height,
            hAlign: hAlign,
            vAlign: 1
        );
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        IsOn = !IsOn;
    }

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

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int h = HasExplicitHeight ? Height : Tokens.ControlHeightSm;
        bool hasText = !string.IsNullOrEmpty(Text);

        // Icon-only: a square at control height (matches the web size=icon toggle).
        if (Icon is not null && !hasText)
            return new Layout.Size(HasExplicitWidth ? Width : Tokens.ControlHeightSm, h);

        var (tw, _) = Renderer.MeasureText(Text, Tokens.FontSizeSm, fontWeight: 700);
        int w = Icon is null ? (int)tw + 24 : 8 + (int)IconSize + 6 + (int)tw + 12;
        return new Layout.Size(HasExplicitWidth ? Width : w, h);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // Pill button sized to its label on a solid/bordered background; cap so a stretching
        // parent can't spread it into a full-width bar with the label centred in empty space.
        var natural = MeasureOverride(new Layout.Size(bounds.Width, bounds.Height));
        base.ArrangeOverride(
            new Layout.Rectangle(
                bounds.X,
                bounds.Y,
                Math.Min(bounds.Width, natural.Width),
                Math.Min(bounds.Height, natural.Height)
            )
        );
    }
}
