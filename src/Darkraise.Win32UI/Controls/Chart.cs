namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Minimal line / bar chart — placeholder for the web template's
/// <c>&lt;Chart&gt;</c> wrappers around <c>recharts</c>. Renders a
/// single series with axis lines.
/// </summary>
/// <remarks>
/// A real charting library lives outside the framework's scope. This
/// control gives apps a "good enough" rectangular plot for KPI cards;
/// for serious charting (legends, multi-series, tooltips, brushing,
/// axes ticks) a dedicated charting layer or third-party integration
/// would land separately.
/// </remarks>
public class Chart : Control
{
    public Chart()
    {
        UsesBoxModel = true;
    }

    public enum ChartKind
    {
        Line,
        Bar,
        Area,
    }

    public ChartKind Kind { get; set; } = ChartKind.Line;
    public double[] Series { get; set; } = [];

    protected override BoxStyle ComputeBoxStyle() =>
        new() { Background = Tokens.Surface1, Radius = new CornerRadius(Tokens.RadiusLg) };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (Series.Length < 2)
            return;
        double min = double.MaxValue,
            max = double.MinValue;
        foreach (var v in Series)
        {
            if (v < min)
                min = v;
            if (v > max)
                max = v;
        }
        if (max == min)
            max = min + 1;

        int n = Series.Length;
        float dx = contentArea.Width / (float)(n - 1);
        float Map(double v) => contentArea.Y + contentArea.Height - (float)((v - min) / (max - min) * contentArea.Height);

        var color = Tokens.Primary.Base;

        switch (Kind)
        {
            case ChartKind.Line:
            case ChartKind.Area:
                using (var path = ctx.CreatePath())
                {
                    path.MoveTo(contentArea.X, Map(Series[0]));
                    for (int i = 1; i < n; i++)
                        path.LineTo(contentArea.X + i * dx, Map(Series[i]));
                    if (Kind == ChartKind.Area)
                    {
                        path.LineTo(contentArea.X + (n - 1) * dx, contentArea.Y + contentArea.Height);
                        path.LineTo(contentArea.X, contentArea.Y + contentArea.Height);
                        path.CloseFigure();
                        ctx.FillPath(path, new Color(color.R, color.G, color.B, 40));
                    }
                    else
                    {
                        ctx.StrokePath(path, color, 2f, lineCap: 2);
                    }
                }
                break;
            case ChartKind.Bar:
                float barW = dx * 0.7f;
                for (int i = 0; i < n; i++)
                {
                    float bx = contentArea.X + i * dx - barW / 2f;
                    float by = Map(Series[i]);
                    ctx.FillRectangle(bx, by, barW, contentArea.Y + contentArea.Height - by, color);
                }
                break;
        }
    }
}
