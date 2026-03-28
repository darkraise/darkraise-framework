namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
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

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var pathData = IconData.GetPathData(Kind);
        if (pathData is null) return;

        var color = ResolveColor(Color);
        float x = (e.ClipBounds.Width - _iconSize) / 2f;
        float y = (e.ClipBounds.Height - _iconSize) / 2f;
        float scale = _iconSize / 24f;

        var state = e.Context.SaveState();
        e.Context.Translate(x, y);
        e.Context.Scale(scale, scale);

        using var path = e.Context.CreatePath();
        SvgPathParser.ParseToPath(path, pathData);
        e.Context.StrokePath(path, color, _strokeThickness / scale,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound);

        e.Context.RestoreState(state);
    }

    public override Size MeasureOverride(Size available)
    {
        int s = (int)_iconSize;
        return new Size(Width > 0 ? Width : s, Height > 0 ? Height : s);
    }
}
