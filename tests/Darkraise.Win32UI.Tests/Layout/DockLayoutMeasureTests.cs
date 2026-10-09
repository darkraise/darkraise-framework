namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DockLayoutMeasureTests
{
    public DockLayoutMeasureTests() => ThemeManager.Initialize();

    private static Panel Docked(params (Control Child, DockPosition Dock)[] items)
    {
        var panel = new Panel();
        var dock = new DockLayout();
        foreach (var (child, position) in items)
        {
            dock.SetDockPosition(child, position);
            panel.Add(child);
        }
        panel.Layout = dock;
        return panel;
    }

    [Fact]
    public void FillStacksOnTheDockedExtent_NotBesideIt()
    {
        var panel = Docked((new Panel { Height = 40 }, DockPosition.Bottom), (new Panel { Height = 300 }, DockPosition.Fill));

        // The footer is space the fill child does NOT get to occupy, so the container needs both.
        Assert.Equal(340, panel.Measure(new Size(400, 4096)).Height);
    }

    [Fact]
    public void FillStacksOnEveryDockedBand()
    {
        var panel = Docked(
            (new Panel { Height = 30 }, DockPosition.Top),
            (new Panel { Height = 40 }, DockPosition.Bottom),
            (new Panel { Height = 300 }, DockPosition.Fill)
        );

        Assert.Equal(370, panel.Measure(new Size(400, 4096)).Height);
    }

    [Fact]
    public void FillStacksOnSideBandsHorizontally()
    {
        var panel = Docked((new Panel { Width = 120 }, DockPosition.Left), (new Panel { Width = 200 }, DockPosition.Fill));

        Assert.Equal(320, panel.Measure(new Size(4096, 400)).Width);
    }

    [Fact]
    public void DockedBandsAloneStillSum()
    {
        var panel = Docked((new Panel { Height = 30 }, DockPosition.Top), (new Panel { Height = 40 }, DockPosition.Bottom));

        Assert.Equal(70, panel.Measure(new Size(400, 4096)).Height);
    }

    [Fact]
    public void CrossAxisTakesTheWidestChild()
    {
        var panel = Docked(
            (new Panel { Width = 100, Height = 40 }, DockPosition.Bottom),
            (new Panel { Width = 250, Height = 300 }, DockPosition.Fill)
        );

        Assert.Equal(250, panel.Measure(new Size(400, 4096)).Width);
    }

    [Fact]
    public void PaddingCountsOnceOnEachAxis()
    {
        var panel = Docked((new Panel { Height = 40 }, DockPosition.Bottom), (new Panel { Height = 300 }, DockPosition.Fill));
        panel.Padding = new Padding(10);

        Assert.Equal(360, panel.Measure(new Size(400, 4096)).Height);
    }
}
