namespace Darkraise.Win32UI.Controls;

using System.Windows.Input;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Button : Control
{
    public Button()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private string _text = "";
    private (float W, float H) _textSize;
    private string? _measuredForText;

    public string Text
    {
        get => _text;
        set
        {
            _text = value;
            _measuredForText = null;
            Invalidate();
        }
    }

    public ButtonVariant Variant { get; set; } = ButtonVariant.Secondary;
    public ICommand? Command { get; set; }
    public object? CommandParameter { get; set; }

    /// <summary>
    /// Custom color set override. When set, uses these colors instead of theme tokens
    /// for the button background/foreground. Useful for showing specific colors (e.g., accent previews).
    /// </summary>
    private Theming.ColorSet? _customColors;
    public Theming.ColorSet? CustomColors
    {
        get => _customColors;
        set
        {
            _customColors = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, _, border) = GetColors();
        // Buttons carry a subtle fixed drop shadow (Tokens.ShadowButton) and the
        // Radius axis via RadiusButton (so Pill ramps up to 9999 for a true
        // capsule shape). Height comes from the fixed cell-size token that
        // MeasureOverride consumes.
        return new BoxStyle
        {
            Background = bg.A > 0 ? bg : null,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = new CornerRadius(Tokens.RadiusButton),
            Shadows = Tokens.ShadowButton,
            FocusRing = IsFocusVisible ? FocusRing.Inset(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var (_, fg, _) = GetColors();
        if (string.IsNullOrEmpty(Text))
            return;

        var fontSize = Tokens.FontSizeMd;
        var fontStyle = Tokens.FontWeightMedium >= 600 ? 1 : 0;

        // Cache text measurement to avoid per-frame COM allocations
        if (_measuredForText != Text)
        {
            _textSize = ctx.MeasureText(Text, Tokens.FontFamily, fontSize, fontStyle, contentArea.Width);
            _measuredForText = Text;
        }
        var (tw, th) = _textSize;
        float textX = contentArea.X + (contentArea.Width - tw) / 2f;
        float textY = contentArea.Y + MathF.Floor((contentArea.Height - th) / 2f);

        ctx.DrawText(Text, Tokens.FontFamily, fontSize, fontStyle, fg, textX, textY, tw + 1, th + 1, hAlign: 0, vAlign: 0);
    }

    private (Color bg, Color fg, Color? border) GetColors()
    {
        if (!Enabled)
        {
            return Variant switch
            {
                ButtonVariant.Primary or ButtonVariant.Destructive => (Tokens.Surface2, Tokens.ForegroundSubtle, null),
                _ => (Tokens.Surface1, Tokens.ForegroundSubtle, (Color?)Tokens.Border),
            };
        }

        // Custom color override (e.g., for accent/surface preview buttons)
        if (CustomColors is { } custom)
        {
            return (
                IsPressed ? custom.Pressed
                : IsHovered ? custom.Hover
                : custom.Base,
                custom.Foreground,
                (Color?)Tokens.Border
            );
        }

        return Variant switch
        {
            ButtonVariant.Primary => (
                IsPressed ? Tokens.Primary.Pressed
                : IsHovered ? Tokens.Primary.Hover
                : Tokens.Primary.Base,
                Tokens.Primary.Foreground,
                null
            ),
            ButtonVariant.Destructive => (
                IsPressed ? Tokens.Destructive.Pressed
                : IsHovered ? Tokens.Destructive.Hover
                : Tokens.Destructive.Base,
                Tokens.Destructive.Foreground,
                null
            ),
            // Ghost mirrors the web template's `text-muted-foreground` at rest;
            // hover swaps to the full foreground over a low-contrast surface fill.
            ButtonVariant.Ghost => (
                IsPressed ? Tokens.Surface3
                : IsHovered ? Tokens.Surface2
                : Color.Transparent,
                IsHovered ? Tokens.Foreground : Tokens.ForegroundMuted,
                null
            ),
            // Outline matches the web template: a primary-tinted 60% alpha
            // border that signals the variant's brand tone without filling the
            // surface. Hover saturates the border (90%) and adds a subtle accent wash.
            ButtonVariant.Outline => (
                IsPressed ? Tokens.Surface3
                : IsHovered ? Tokens.Surface2
                : Color.Transparent,
                Tokens.Foreground,
                (Color?)(IsHovered ? Tokens.Primary.Base.WithAlpha(230) : Tokens.Primary.Base.WithAlpha(153))
            ),
            _ => ( // Secondary (default)
                IsPressed ? Tokens.Surface3
                : IsHovered ? Tokens.Surface2
                : Tokens.Surface1,
                Tokens.Foreground,
                (Color?)Tokens.Border
            ),
        };
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        if (Command?.CanExecute(CommandParameter) == true)
            Command.Execute(CommandParameter);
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

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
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

    public override Size MeasureOverride(Size available)
    {
        if (Width > 0 && Height > 0)
            return new Size(Width, Height);
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var textW = string.IsNullOrEmpty(Text) ? 0 : (int)Renderer.MeasureText(Text, Tokens.FontSizeMd).Width;
        var w = Width > 0 ? Width : textW + Tokens.ButtonPaddingX * 2;
        return new Size(w, h);
    }
}
