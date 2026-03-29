namespace Darkraise.Win32UI.Controls;

using System.Windows.Input;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Button : Control
{
    public Button() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

    private string _text = "";

    public string Text
    {
        get => _text;
        set { _text = value; Invalidate(); }
    }

    public ButtonVariant Variant { get; set; } = ButtonVariant.Secondary;
    public ICommand? Command { get; set; }
    public object? CommandParameter { get; set; }

    /// <summary>
    /// Custom color set override. When set, uses these colors instead of theme tokens
    /// for the button background/foreground. Useful for showing specific colors (e.g., accent previews).
    /// </summary>
    public Theming.ColorSet? CustomColors { get; set; }

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, _, border) = GetColors();
        return new BoxStyle
        {
            Background = bg.A > 0 ? bg : null,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            Shadows = Variant == ButtonVariant.Primary ? BoxShadow.ShadowSm : default,
            FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var (_, fg, _) = GetColors();
        if (!string.IsNullOrEmpty(Text))
            Renderer.DrawText(ctx, Text, fg,
                contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height,
                Tokens.FontSizeMd, Tokens.FontWeightMedium,
                hAlign: 1, vAlign: 1);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND mode: renderer doesn't run, so paint box chrome manually
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Background + border
        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, style.Radius.Uniform,
                style.Background.Value, style.BorderColor.Value, style.BorderWidth);
        else if (style.Background.HasValue)
            e.Context.FillRoundedRect(0, 0, w, h, style.Radius.Uniform, style.Background.Value);
        else if (style.BorderColor.HasValue)
            e.Context.DrawRoundedRect(0, 0, w, h, style.Radius.Uniform, style.BorderColor.Value);

        // Content
        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));

        // Focus ring
        if (style.FocusRing is { } ring)
            e.Context.DrawRoundedRect(-ring.Offset, -ring.Offset,
                w + ring.Offset * 2, h + ring.Offset * 2,
                style.Radius.Uniform + ring.Offset, ring.Color, ring.Width);
    }

    private (Color bg, Color fg, Color? border) GetColors()
    {
        if (!Enabled)
        {
            return Variant switch
            {
                ButtonVariant.Primary or ButtonVariant.Destructive =>
                    (Tokens.Surface2, Tokens.ForegroundSubtle, null),
                _ =>
                    (Tokens.Surface1, Tokens.ForegroundSubtle, (Color?)Tokens.Border),
            };
        }

        // Custom color override (e.g., for accent/surface preview buttons)
        if (CustomColors is { } custom)
        {
            return (
                IsPressed ? custom.Pressed : IsHovered ? custom.Hover : custom.Base,
                custom.Foreground,
                (Color?)Tokens.Border);
        }

        return Variant switch
        {
            ButtonVariant.Primary => (
                IsPressed ? Tokens.Primary.Pressed : IsHovered ? Tokens.Primary.Hover : Tokens.Primary.Base,
                Tokens.Primary.Foreground,
                null),
            ButtonVariant.Destructive => (
                IsPressed ? Tokens.Destructive.Pressed : IsHovered ? Tokens.Destructive.Hover : Tokens.Destructive.Base,
                Tokens.Destructive.Foreground,
                null),
            ButtonVariant.Ghost => (
                IsPressed ? Tokens.Surface3 : IsHovered ? Tokens.Surface2 : Color.Transparent,
                Tokens.Foreground,
                null),
            ButtonVariant.Outline => (
                IsPressed ? Tokens.Surface3 : IsHovered ? Tokens.Surface2 : Color.Transparent,
                Tokens.Foreground,
                (Color?)(IsHovered ? Tokens.BorderHover : Tokens.Border)),
            _ => ( // Secondary (default)
                IsPressed ? Tokens.Surface3 : IsHovered ? Tokens.Surface2 : Tokens.Surface1,
                Tokens.Foreground,
                (Color?)Tokens.Border),
        };
    }

    protected internal override void OnClick()
    {
        if (Command?.CanExecute(CommandParameter) == true)
            Command.Execute(CommandParameter);
    }

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }
    protected internal override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }
    protected internal override void OnMouseDown(MouseButton button, int x, int y) { base.OnMouseDown(button, x, y); InvalidateBoxStyle(); }
    protected internal override void OnMouseUp(MouseButton button, int x, int y) { base.OnMouseUp(button, x, y); InvalidateBoxStyle(); }
    protected internal override void OnGotFocus() { base.OnGotFocus(); InvalidateBoxStyle(); }
    protected internal override void OnLostFocus() { base.OnLostFocus(); InvalidateBoxStyle(); }

    public override Size MeasureOverride(Size available)
    {
        if (Width > 0 && Height > 0) return new Size(Width, Height);
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var textW = string.IsNullOrEmpty(Text) ? 0 : (int)(Text.Length * Tokens.FontSizeMd * 0.6f);
        var w = Width > 0 ? Width : textW + Tokens.SpacingLg * 2;
        return new Size(w, h);
    }
}
