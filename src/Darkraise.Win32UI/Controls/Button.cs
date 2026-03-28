namespace Darkraise.Win32UI.Controls;

using System.Windows.Input;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Button : Control
{
    public Button() { Cursor = CursorType.Hand; Focusable = true; }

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

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var (bg, fg, borderColor) = GetColors();
        var radius = Tokens.RadiusMd;
        var w = (float)e.ClipBounds.Width;
        var h = (float)e.ClipBounds.Height;

        // Background + border (CSS-style: fill outer with border, inner with bg)
        if (borderColor.HasValue && bg.A > 0)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, radius, bg, borderColor.Value);
        else if (bg.A > 0)
            e.Context.FillRoundedRect(0, 0, w, h, radius, bg);
        else if (borderColor.HasValue)
            e.Context.DrawRoundedRect(0, 0, w, h, radius, borderColor.Value);

        // Centered text
        if (!string.IsNullOrEmpty(Text))
            Renderer.DrawText(e.Context, Text, fg,
                0, 0, w, h,
                Tokens.FontSizeMd, Tokens.FontWeightMedium,
                hAlign: 1, vAlign: 1);

        // Focus ring
        if (IsFocused)
            e.Context.DrawRoundedRect(1, 1, w - 2, h - 2, Math.Max(radius - 1, 0), Tokens.Primary.Base);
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

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); Invalidate(); }
    protected internal override void OnMouseLeave() { base.OnMouseLeave(); Invalidate(); }
    protected internal override void OnMouseDown(MouseButton button, int x, int y) { base.OnMouseDown(button, x, y); Invalidate(); }
    protected internal override void OnMouseUp(MouseButton button, int x, int y) { base.OnMouseUp(button, x, y); Invalidate(); }
    protected internal override void OnGotFocus() { base.OnGotFocus(); Invalidate(); }
    protected internal override void OnLostFocus() { base.OnLostFocus(); Invalidate(); }

    public override Size MeasureOverride(Size available)
    {
        if (Width > 0 && Height > 0) return new Size(Width, Height);
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var textW = string.IsNullOrEmpty(Text) ? 0 : (int)(Text.Length * Tokens.FontSizeMd * 0.6f);
        var w = Width > 0 ? Width : textW + Tokens.SpacingLg * 2;
        return new Size(w, h);
    }
}
