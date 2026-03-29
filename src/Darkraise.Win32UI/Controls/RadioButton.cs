namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class RadioButton : Control
{
    public RadioButton() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

    private int _indicatorSize;
    private int _indicatorGap;
    private int _innerDotDiameter;

    /// <summary>Size of the radio circle. 0 = use theme default (SpacingLg + 2).</summary>
    public int IndicatorSize
    {
        get => _indicatorSize > 0 ? _indicatorSize : Tokens.SpacingLg + 2;
        set => _indicatorSize = value;
    }

    /// <summary>Gap between indicator and text. 0 = use theme default (SpacingSm).</summary>
    public int IndicatorGap
    {
        get => _indicatorGap > 0 ? _indicatorGap : Tokens.SpacingSm;
        set => _indicatorGap = value;
    }

    /// <summary>Diameter of the inner dot when selected. 0 = use theme default (IndicatorSize / 3).</summary>
    public int InnerDotDiameter
    {
        get => _innerDotDiameter > 0 ? _innerDotDiameter : IndicatorSize / 3;
        set => _innerDotDiameter = value;
    }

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

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle
    {
        FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;

        // Indicator circle — vertically centered
        float indicatorY = (h - IndicatorSize) / 2f;

        DrawIndicator(ctx, contentArea.X, contentArea.Y + indicatorY);

        // Label text — vertically centered, left-aligned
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

        // Indicator circle — vertically centered
        float indicatorY = (h - IndicatorSize) / 2f;

        // Focus ring
        if (IsFocused)
            e.Context.DrawEllipse(-2, indicatorY - 2, IndicatorSize + 4, IndicatorSize + 4,
                Tokens.Primary.Base, 2f);

        DrawIndicator(e.Context, 0, indicatorY);

        // Label text — vertically centered, left-aligned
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

        if (!Enabled)
        {
            ctx.FillEllipse(x, y, s, s, Tokens.Surface2);
            ctx.DrawEllipse(x, y, s, s, Tokens.Border);
            return;
        }

        if (_isSelected)
        {
            var fill = IsPressed ? Tokens.Primary.Pressed
                : IsHovered ? Tokens.Primary.Hover
                : Tokens.Primary.Base;
            ctx.FillEllipse(x, y, s, s, fill);

            // Inner white dot — 6px diameter, centered
            float dotOffset = (s - InnerDotDiameter) / 2f;
            ctx.FillEllipse(x + dotOffset, y + dotOffset,
                InnerDotDiameter, InnerDotDiameter, Color.FromArgb(255, 255, 255, 255));
        }
        else
        {
            var fill = IsPressed ? Tokens.Surface3
                : IsHovered ? Tokens.Surface2
                : Tokens.Surface1;
            ctx.FillEllipse(x, y, s, s, fill);
            ctx.DrawEllipse(x, y, s, s, IsPressed ? Tokens.BorderFocus : Tokens.Border);
        }
    }

    protected internal override void OnClick()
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
