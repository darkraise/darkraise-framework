using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>The curve's channel buttons: a segmented control with a dot in each channel's own colour before its name.</summary>
internal sealed class CurveChannelPicker : SegmentedControl
{
    private static readonly CurveChannel[] Channels = Enum.GetValues<CurveChannel>();

    protected override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea) => PaintDots(ctx);

    internal void PaintDotsForTest(IDrawingContext ctx) => PaintDots(ctx);

    private void PaintDots(IDrawingContext ctx)
    {
        if (Items.Count == 0)
            return;
        float segment = (float)Width / Items.Count;
        float size = EditorMetrics.CurveChannelDot;
        for (int i = 0; i < Items.Count && i < Channels.Length; i++)
        {
            int weight = i == SelectedIndex ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
            float text = ThemeRenderer.MeasureText(Items[i], Tokens.FontSizeSm, weight).Width;
            float x = i * segment + (segment - text) / 2 - EditorMetrics.CurveChannelDotGap - size;
            ctx.FillEllipse(x, (Height - size) / 2, size, size, CurveChannelColors.Ink(Channels[i], Tokens));
        }
    }
}
