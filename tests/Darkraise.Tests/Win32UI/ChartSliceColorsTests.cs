namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ChartSliceColorsTests
{
    public ChartSliceColorsTests() => ThemeManager.Initialize();

    private static readonly Color Success = new(30, 180, 90);
    private static readonly Color Failure = new(220, 50, 60);

    private static Chart Donut()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Donut,
            Labels = ["Succeeded", "Failed", "Skipped"],
            Width = 300,
            Height = 220,
            Animate = false,
            ShowLegend = false,
        };
        chart.AddSeries(new ChartSeries("", [50, 30, 20]));
        return chart;
    }

    [Fact]
    public void SliceColors_OverrideThePaletteByLabelIndex()
    {
        var chart = Donut();
        chart.SliceColors = [Success, null, Failure];

        var slices = chart.VisibleSlices();

        var palette = ThemeManager.Current.ChartColors;
        Assert.Equal(Success, slices[0].Color);
        Assert.Equal(palette[1 % palette.Length], slices[1].Color); // null entry falls back to its palette slot
        Assert.Equal(Failure, slices[2].Color);
    }

    [Fact]
    public void SliceColors_ShorterList_FallsBackToPaletteForTheRest()
    {
        var chart = Donut();
        chart.SliceColors = [Success];

        var slices = chart.VisibleSlices();

        var palette = ThemeManager.Current.ChartColors;
        Assert.Equal(Success, slices[0].Color);
        Assert.Equal(palette[1 % palette.Length], slices[1].Color);
        Assert.Equal(palette[2 % palette.Length], slices[2].Color);
    }

    [Fact]
    public void SliceColors_Null_KeepsThePalette()
    {
        var chart = Donut();
        var palette = ThemeManager.Current.ChartColors;
        Assert.Equal(palette[0], chart.VisibleSlices()[0].Color);
    }

    [Fact]
    public void SliceColors_FlowToTheLegendSwatches()
    {
        var chart = Donut();
        chart.ShowLegend = true;
        chart.SliceColors = [Success, null, Failure];

        var ctx = ChartRenderTests.Render(chart, 300, 220);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == Success);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == Failure);
    }

    [Fact]
    public void SliceColors_DoNotAffectCartesianSeries()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Bar,
            Labels = ["A", "B"],
            Width = 300,
            Height = 220,
            Animate = false,
        };
        chart.AddSeries(new ChartSeries("one", [10, 20]));
        chart.SliceColors = [Success];

        var ctx = ChartRenderTests.Render(chart, 300, 220);

        Assert.DoesNotContain(ctx.Rects, r => r.Color == Success);
    }
}
