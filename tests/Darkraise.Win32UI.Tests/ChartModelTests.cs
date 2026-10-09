namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ChartModelTests
{
    public ChartModelTests() => ThemeManager.Initialize();

    [Fact]
    public void AddRemoveClear_ManageSeriesList()
    {
        var chart = new Chart();
        chart.AddSeries(new ChartSeries("Revenue", [1, 2, 3]));
        chart.AddSeries(new ChartSeries("Costs", [4, 5, 6]));
        Assert.Equal(2, chart.SeriesList.Count);

        chart.RemoveSeries("Revenue");
        Assert.Single(chart.SeriesList);
        Assert.Equal("Costs", chart.SeriesList[0].Name);

        chart.ClearSeries();
        Assert.Empty(chart.SeriesList);
    }

    [Fact]
    public void SeriesProperty_MapsToSingleAnonymousSeries()
    {
        var chart = new Chart { Series = [1, 2, 3] };
        Assert.Single(chart.SeriesList);
        Assert.Equal("", chart.SeriesList[0].Name);
        Assert.Equal([1, 2, 3], chart.Series);

        chart.Series = [9, 8]; // replaces, never accumulates
        Assert.Single(chart.SeriesList);
        Assert.Equal([9, 8], chart.SeriesList[0].Values);
    }

    [Fact]
    public void ScatterSeries_CarriesPoints()
    {
        var s = new ChartSeries("pts", [(1.0, 2.0), (3.0, 4.0)]);
        Assert.Equal(2, s.Points.Length);
        Assert.Empty(s.Values);
    }

    [Fact]
    public void Defaults_MatchSpec()
    {
        var chart = new Chart();
        Assert.True(chart.ShowLegend);
        Assert.True(chart.ShowGrid);
        Assert.True(chart.ShowAxes);
        Assert.True(chart.Animate);
        Assert.False(chart.Stacked);
        Assert.False(chart.Horizontal);
        Assert.False(chart.Smooth);
        Assert.Equal(0.6f, chart.DonutRatio);
    }

    [Fact]
    public void DonutRatio_ClampsBeforeGuarding()
    {
        var chart = new Chart { DonutRatio = 1.5f };
        Assert.Equal(0.9f, chart.DonutRatio);
        chart.DonutRatio = 2f; // same effective value — must stay clamped
        Assert.Equal(0.9f, chart.DonutRatio);
    }
}
