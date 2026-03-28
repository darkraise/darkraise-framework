namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class CheckBox : Control
{
    public CheckBox() { Cursor = CursorType.Hand; }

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

    protected override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Background
        GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, w, h, Tokens.Background);

        // Indicator box — vertically centered
        float indicatorY = (h - IndicatorSize) / 2f;
        DrawIndicator(e.Graphics, 0, indicatorY);

        // Label text — vertically centered, left-aligned, to the right of the indicator
        if (!string.IsNullOrEmpty(_text))
        {
            var fg = Enabled ? Tokens.Foreground : Tokens.ForegroundSubtle;
            float textX = IndicatorSize + IndicatorGap;
            Renderer.DrawText(e.Graphics, _text, fg,
                textX, 0, w - textX, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
    }

    private void DrawIndicator(IntPtr graphics, float x, float y)
    {
        float s = IndicatorSize;
        float radius = Tokens.RadiusSm;

        if (!Enabled)
        {
            GdiPlusRenderer.FillRoundedRect(graphics, x, y, s, s, radius, Tokens.Surface2);
            GdiPlusRenderer.DrawRoundedRect(graphics, x, y, s, s, radius, Tokens.Border);
            return;
        }

        if (_isChecked || _isIndeterminate)
        {
            var fill = IsHovered ? Tokens.Primary.Hover : Tokens.Primary.Base;
            GdiPlusRenderer.FillRoundedRect(graphics, x, y, s, s, radius, fill);
        }
        else
        {
            var fill = IsHovered ? Tokens.Surface2 : Tokens.Surface1;
            GdiPlusRenderer.FillRoundedRect(graphics, x, y, s, s, radius, fill);
            GdiPlusRenderer.DrawRoundedRect(graphics, x, y, s, s, radius, Tokens.Border);
        }

        var white = Color.FromArgb(255, 255, 255, 255);

        if (_isChecked)
        {
            // Checkmark: V-shape scaled to indicator box
            // Base coords (18x18): Line1 (4,9)→(7,12), Line2 (7,12)→(13,6)
            GdiPlusRenderer.DrawLine(graphics, x + 4, y + 9, x + 7, y + 12, white, 2f);
            GdiPlusRenderer.DrawLine(graphics, x + 7, y + 12, x + 13, y + 6, white, 2f);
        }
        else if (_isIndeterminate)
        {
            // Horizontal dash: (5,9)→(13,9)
            GdiPlusRenderer.DrawLine(graphics, x + 5, y + 9, x + 13, y + 9, white, 2f);
        }
    }

    protected override void OnClick()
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

    protected override void OnMouseEnter() { base.OnMouseEnter(); Invalidate(); }
    protected override void OnMouseLeave() { base.OnMouseLeave(); Invalidate(); }
    protected override void OnMouseDown(MouseButton button, int x, int y) { base.OnMouseDown(button, x, y); Invalidate(); }
    protected override void OnMouseUp(MouseButton button, int x, int y) { base.OnMouseUp(button, x, y); Invalidate(); }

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
