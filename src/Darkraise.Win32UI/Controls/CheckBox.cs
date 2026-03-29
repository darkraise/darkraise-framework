namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class CheckBox : Control
{
    public CheckBox() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

    private int _indicatorSize;
    private int _indicatorGap;

    /// <summary>Size of the check indicator square. 0 = use theme default (SpacingLg + 2).</summary>
    public int IndicatorSize
    {
        get => _indicatorSize > 0 ? _indicatorSize : Tokens.SpacingLg + 2; // 18 by default
        set => _indicatorSize = value;
    }

    /// <summary>Gap between indicator and text. 0 = use theme default (SpacingSm).</summary>
    public int IndicatorGap
    {
        get => _indicatorGap > 0 ? _indicatorGap : Tokens.SpacingSm; // 8 by default
        set => _indicatorGap = value;
    }

    private string _text = "";
    private bool _isChecked;
    private bool _isIndeterminate;

    public string Text
    {
        get => _text;
        set { _text = value; Invalidate(); }
    }

    public bool IsChecked
    {
        get => _isChecked;
        set { _isChecked = value; _isIndeterminate = false; Invalidate(); CheckedChanged?.Invoke(value); }
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        set { _isIndeterminate = value; if (value) _isChecked = false; Invalidate(); }
    }

    public event Action<bool>? CheckedChanged;

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle
    {
        FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;

        // Indicator box — vertically centered
        float indicatorY = (h - IndicatorSize) / 2f;

        DrawIndicator(ctx, contentArea.X, contentArea.Y + indicatorY);

        // Label text — vertically centered, left-aligned, to the right of the indicator
        if (!string.IsNullOrEmpty(_text))
        {
            var fg = Enabled ? Tokens.Foreground : Tokens.ForegroundSubtle;
            float textX = contentArea.X + IndicatorSize + IndicatorGap;
            Renderer.DrawText(ctx, _text, fg,
                textX, contentArea.Y, w - IndicatorSize - IndicatorGap, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Indicator box — vertically centered
        float indicatorY = (h - IndicatorSize) / 2f;

        // Focus ring
        if (IsFocused)
            e.Context.DrawRoundedRect(-2, indicatorY - 2, IndicatorSize + 4, IndicatorSize + 4,
                Tokens.RadiusSm + 2, Tokens.Primary.Base, 2f);

        DrawIndicator(e.Context, 0, indicatorY);

        // Label text — vertically centered, left-aligned, to the right of the indicator
        if (!string.IsNullOrEmpty(_text))
        {
            var fg = Enabled ? Tokens.Foreground : Tokens.ForegroundSubtle;
            float textX = IndicatorSize + IndicatorGap;
            Renderer.DrawText(e.Context, _text, fg,
                textX, 0, w - textX, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
    }

    private void DrawIndicator(IDrawingContext ctx, float x, float y)
    {
        float s = IndicatorSize;
        float radius = Tokens.RadiusSm;

        if (!Enabled)
        {
            ctx.FillRoundedRect(x, y, s, s, radius, Tokens.Surface2);
            ctx.DrawRoundedRect(x, y, s, s, radius, Tokens.Border);
            return;
        }

        if (_isChecked || _isIndeterminate)
        {
            var fill = IsPressed ? Tokens.Primary.Pressed
                : IsHovered ? Tokens.Primary.Hover
                : Tokens.Primary.Base;
            ctx.FillRoundedRect(x, y, s, s, radius, fill);
        }
        else
        {
            var fill = IsPressed ? Tokens.Surface3
                : IsHovered ? Tokens.Surface2
                : Tokens.Surface1;
            ctx.FillRoundedRect(x, y, s, s, radius, fill);
            ctx.DrawRoundedRect(x, y, s, s, radius, IsPressed ? Tokens.BorderFocus : Tokens.Border);
        }

        var white = Color.FromArgb(255, 255, 255, 255);

        float scale = s / 18f;
        if (_isChecked)
        {
            // Checkmark: V-shape scaled to indicator box
            ctx.DrawLine(x + 4 * scale, y + 9 * scale, x + 7 * scale, y + 12 * scale, white, 2f);
            ctx.DrawLine(x + 7 * scale, y + 12 * scale, x + 13 * scale, y + 6 * scale, white, 2f);
        }
        else if (_isIndeterminate)
        {
            // Horizontal dash
            ctx.DrawLine(x + 5 * scale, y + 9 * scale, x + 13 * scale, y + 9 * scale, white, 2f);
        }
    }

    protected internal override void OnClick()
    {
        if (!Enabled) return;

        if (_isIndeterminate)
        {
            _isIndeterminate = false;
            _isChecked = true;
        }
        else
        {
            _isChecked = !_isChecked;
        }

        Invalidate();
        CheckedChanged?.Invoke(_isChecked);
    }

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }
    protected internal override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }
    protected internal override void OnMouseDown(MouseButton button, int x, int y) { base.OnMouseDown(button, x, y); InvalidateBoxStyle(); }
    protected internal override void OnMouseUp(MouseButton button, int x, int y) { base.OnMouseUp(button, x, y); InvalidateBoxStyle(); }
    protected internal override void OnGotFocus() { base.OnGotFocus(); InvalidateBoxStyle(); }
    protected internal override void OnLostFocus() { base.OnLostFocus(); InvalidateBoxStyle(); }

    public override Size MeasureOverride(Size available)
    {
        float fontSize = Tokens.FontSizeMd;
        int textWidth = string.IsNullOrEmpty(_text) ? 0 : (int)(_text.Length * fontSize * 0.6f);
        int contentWidth = IndicatorSize + (textWidth > 0 ? IndicatorGap + textWidth : 0);
        int w = Width > 0 ? Width : contentWidth + Margin.Left + Margin.Right;
        int textHeight = (int)(fontSize + 4);
        int h = Height > 0 ? Height : Math.Max(IndicatorSize, textHeight) + Margin.Top + Margin.Bottom;
        return new Size(w, h);
    }
}
