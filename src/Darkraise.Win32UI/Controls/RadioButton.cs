namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class RadioButton : Control
{
    private const int IndicatorSize = 18;
    private const int IndicatorGap = 8;
    private const int InnerDotDiameter = 6;

    private string _text = "";
    private bool _isSelected;

    public string Text
    {
        get => _text;
        set { _text = value; Invalidate(); }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; Invalidate(); }
    }

    public string GroupName { get; set; } = "";

    public event Action<bool>? SelectedChanged;

    protected override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Background
        GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, w, h, Tokens.Background);

        // Indicator circle — vertically centered
        float indicatorY = (h - IndicatorSize) / 2f;
        DrawIndicator(e.Graphics, 0, indicatorY);

        // Label text — vertically centered, left-aligned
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

        if (!Enabled)
        {
            GdiPlusRenderer.FillEllipse(graphics, x, y, s, s, Tokens.Surface2);
            GdiPlusRenderer.DrawEllipse(graphics, x, y, s, s, Tokens.Border);
            return;
        }

        if (_isSelected)
        {
            var fill = IsHovered ? Tokens.Primary.Hover : Tokens.Primary.Base;
            GdiPlusRenderer.FillEllipse(graphics, x, y, s, s, fill);

            // Inner white dot — 6px diameter, centered
            float dotOffset = (s - InnerDotDiameter) / 2f;
            GdiPlusRenderer.FillEllipse(graphics, x + dotOffset, y + dotOffset,
                InnerDotDiameter, InnerDotDiameter, Color.FromArgb(255, 255, 255, 255));
        }
        else
        {
            var fill = IsHovered ? Tokens.Surface2 : Tokens.Surface1;
            GdiPlusRenderer.FillEllipse(graphics, x, y, s, s, fill);
            GdiPlusRenderer.DrawEllipse(graphics, x, y, s, s, Tokens.Border);
        }
    }

    protected override void OnClick()
    {
        if (!Enabled) return;

        _isSelected = true;

        // Deselect siblings with the same GroupName
        if (Parent is ContainerControl container && !string.IsNullOrEmpty(GroupName))
        {
            foreach (var child in container.Children)
            {
                if (child is RadioButton rb && !ReferenceEquals(rb, this) && rb.GroupName == GroupName)
                {
                    rb.IsSelected = false;
                    rb.Invalidate();
                }
            }
        }

        SelectedChanged?.Invoke(true);
        Invalidate();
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
