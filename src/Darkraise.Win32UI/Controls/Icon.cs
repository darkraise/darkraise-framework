namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Icon : Control
{
    public Icon() { UsesBoxModel = true; }

    private IconKind _kind;
    private float _iconSize = 24f;
    private ThemeColor _color = ThemeColor.Default;
    private float _strokeThickness = 2f;

    public IconKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            Invalidate();
        }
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

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var pathData = IconData.GetPathData(Kind);
        if (pathData is null) return;

        var color = ResolveColor(Color);
        float x = contentArea.X + (contentArea.Width - _iconSize) / 2f;
        float y = contentArea.Y + (contentArea.Height - _iconSize) / 2f;
        float scale = _iconSize / 24f;
        if (scale <= 0f) return;

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);

        var state = ctx.SaveState();
        ctx.Translate(x, y);

        ctx.StrokePath(path, color, _strokeThickness,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }

    public override Size MeasureOverride(Size available)
    {
        int s = (int)_iconSize;
        return new Size(Width > 0 ? Width : s, Height > 0 ? Height : s);
    }
}
