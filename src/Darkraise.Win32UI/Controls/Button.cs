namespace Darkraise.Win32UI.Controls;

using System.Windows.Input;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Button : Control
{
    private string _text = "";

    public string Text
    {
        get => _text;
        set { _text = value; Invalidate(); }
    }

    public ButtonVariant Variant { get; set; } = ButtonVariant.Secondary;
    public ICommand? Command { get; set; }
    public object? CommandParameter { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var (bg, fg, borderColor) = GetColors();
        var radius = Tokens.RadiusMd;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Background
        if (bg.A > 0)
            GdiPlusRenderer.FillRoundedRect(e.Graphics, 0, 0, w, h, radius, bg);

        // Border
        if (borderColor.HasValue)
            GdiPlusRenderer.DrawRoundedRect(e.Graphics, 0, 0, w, h, radius, borderColor.Value);

        // Centered text
        if (!string.IsNullOrEmpty(Text))
            Renderer.DrawText(e.Graphics, Text, fg,
                0, 0, w, h,
                Tokens.FontSizeMd, Tokens.FontWeightMedium,
                hAlign: 1, vAlign: 1);

        // Focus ring
        if (IsFocused)
            GdiPlusRenderer.DrawRoundedRect(e.Graphics, -1, -1, w + 2, h + 2, radius + 1,
                Tokens.Primary.Base, 2f);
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
                IsPressed ? Tokens.Surface2 : IsHovered ? Tokens.Surface1 : Color.Transparent,
                Tokens.Foreground,
                null),
            ButtonVariant.Outline => (
                IsPressed ? Tokens.Surface2 : IsHovered ? Tokens.Surface1 : Color.Transparent,
                Tokens.Foreground,
                (Color?)Tokens.Border),
            _ => ( // Secondary (default)
                IsPressed ? Tokens.Surface3 : IsHovered ? Tokens.Surface2 : Tokens.Surface1,
                Tokens.Foreground,
                (Color?)Tokens.Border),
        };
    }

    protected override void OnClick()
    {
        if (Command?.CanExecute(CommandParameter) == true)
            Command.Execute(CommandParameter);
    }

    protected override void OnMouseEnter() { base.OnMouseEnter(); Invalidate(); }
    protected override void OnMouseLeave() { base.OnMouseLeave(); Invalidate(); }
    protected override void OnMouseDown(MouseButton button, int x, int y) { base.OnMouseDown(button, x, y); Invalidate(); }
    protected override void OnMouseUp(MouseButton button, int x, int y) { base.OnMouseUp(button, x, y); Invalidate(); }
    protected override void OnGotFocus() { base.OnGotFocus(); Invalidate(); }
    protected override void OnLostFocus() { base.OnLostFocus(); Invalidate(); }

    public override Size MeasureOverride(Size available)
    {
        if (Width > 0 && Height > 0) return new Size(Width, Height);
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var textW = string.IsNullOrEmpty(Text) ? 0 : (int)(Text.Length * Tokens.FontSizeMd * 0.6f);
        var w = Width > 0 ? Width : textW + Tokens.SpacingLg * 2;
        return new Size(w, h);
    }
}
