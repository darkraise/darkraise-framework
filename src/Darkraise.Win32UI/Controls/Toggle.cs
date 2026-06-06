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
        if (string.IsNullOrEmpty(Text))
            return;
        var fg = IsOn ? Tokens.Primary.Foreground : Tokens.Foreground;
        ctx.DrawText(
            Text,
            Tokens.FontFamily,
            Tokens.FontSizeSm,
            fontStyle: 1,
            fg,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 1,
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
        var (tw, _) = Renderer.MeasureText(Text, Tokens.FontSizeSm, fontWeight: 700);
        return new Layout.Size(HasExplicitWidth ? Width : (int)tw + 24, HasExplicitHeight ? Height : Tokens.ControlHeightSm);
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
