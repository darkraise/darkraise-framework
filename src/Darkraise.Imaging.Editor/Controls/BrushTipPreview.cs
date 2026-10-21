using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Controls;

/// <summary>
/// The brush tip at a glance in the options strip (spec §5.2): the disc grows with the size on a log scale, since
/// sizes run from 1 to 5,000 px, and its solid core grows with the hardness over a soft rim.
/// </summary>
public sealed class BrushTipPreview : Control
{
    private const float MinDiameter = 4f;
    private const byte RimAlpha = 90;

    private double _tipSize = 20;
    private double _hardness = 1;

    public BrushTipPreview()
    {
        Width = EditorMetrics.TipPreview;
        Height = EditorMetrics.TipPreview;
        IsHitTestVisible = false;
    }

    public double TipSize
    {
        get => _tipSize;
        set
        {
            if (_tipSize == value)
                return;
            _tipSize = value;
            Invalidate();
        }
    }

    public double Hardness
    {
        get => _hardness;
        set
        {
            if (_hardness == value)
                return;
            _hardness = value;
            Invalidate();
        }
    }

    internal static float DiameterFor(double size)
    {
        double clamped = Math.Clamp(size, BrushOptionsViewModel.MinSize, BrushOptionsViewModel.MaxSize);
        double t =
            Math.Log(clamped / BrushOptionsViewModel.MinSize)
            / Math.Log(BrushOptionsViewModel.MaxSize / BrushOptionsViewModel.MinSize);
        return MinDiameter + (float)t * (EditorMetrics.TipPreview - MinDiameter);
    }

    internal static float CoreDiameterFor(float diameter, double hardness) => diameter * (float)Math.Clamp(hardness, 0.0, 1.0);

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => Paint(ctx, contentArea);

    internal void Paint(IDrawingContext ctx, Rectangle area)
    {
        var ink = ThemeManager.Current.Foreground;
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        float diameter = DiameterFor(_tipSize);
        ctx.FillEllipse(cx - diameter / 2f, cy - diameter / 2f, diameter, diameter, ink.WithAlpha(RimAlpha));
        float core = CoreDiameterFor(diameter, _hardness);
        if (core > 0f)
            ctx.FillEllipse(cx - core / 2f, cy - core / 2f, core, core, ink);
    }
}
