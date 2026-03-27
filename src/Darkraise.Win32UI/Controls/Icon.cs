namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Icon : Control
{
    private IconKind _kind;
    private float _iconSize = 24f;
    private ThemeColor _color = ThemeColor.Default;
    private float _strokeThickness = 2f;

    public IconKind Kind
    {
        get => _kind;
        set { _kind = value; Invalidate(); }
    }

    public float IconSize
    {
        get => _iconSize;
        set { _iconSize = value; Invalidate(); }
    }

    public ThemeColor Color
    {
        get => _color;
        set { _color = value; Invalidate(); }
    }

    public float StrokeThickness
    {
        get => _strokeThickness;
        set { _strokeThickness = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var color = ResolveColor(Color);
        float x = (e.ClipBounds.Width - _iconSize) / 2f;
        float y = (e.ClipBounds.Height - _iconSize) / 2f;
        IconData.DrawIcon(e.Graphics, _kind, x, y, _iconSize, color.ToArgb(), _strokeThickness);
    }

    public override Size MeasureOverride(Size available)
    {
        int s = (int)_iconSize;
        return new Size(Width > 0 ? Width : s, Height > 0 ? Height : s);
    }
}
