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

    protected override void OnPaint(PaintEventArgs e)
    {
        var pathData = IconData.GetPathData(Kind);
        if (pathData is null) return;

        var color = ResolveColor(Color);
        float x = (e.ClipBounds.Width - _iconSize) / 2f;
        float y = (e.ClipBounds.Height - _iconSize) / 2f;
        float scale = _iconSize / 24f;

        var state = GdiPlusRenderer.SaveState(e.Graphics);
        NativeMethods.GdipTranslateWorldTransform(e.Graphics, x, y, 0);
        NativeMethods.GdipScaleWorldTransform(e.Graphics, scale, scale, 0);

        NativeMethods.GdipCreatePath(0, out var path);
        SvgPathParser.ParseToGdiPath(path, pathData);

        NativeMethods.GdipCreatePen1(color.ToArgb(), _strokeThickness / scale, NativeConstants.UnitPixel, out var pen);
        NativeMethods.GdipSetPenLineCap197819(pen, NativeConstants.LineCapRound, NativeConstants.LineCapRound, NativeConstants.DashCapRound);
        NativeMethods.GdipSetPenLineJoin(pen, NativeConstants.LineJoinRound);
        NativeMethods.GdipDrawPath(e.Graphics, pen, path);
        NativeMethods.GdipDeletePen(pen);
        NativeMethods.GdipDeletePath(path);

        GdiPlusRenderer.RestoreState(e.Graphics, state);
    }

    public override Size MeasureOverride(Size available)
    {
        int s = (int)_iconSize;
        return new Size(Width > 0 ? Width : s, Height > 0 ? Height : s);
    }
}
