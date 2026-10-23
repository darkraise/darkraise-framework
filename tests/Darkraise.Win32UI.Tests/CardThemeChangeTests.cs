namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CardThemeChangeTests
{
    public CardThemeChangeTests() => ThemeManager.Initialize();

    [Fact]
    public void ThemeChange_KeepsALayoutTheCallerSet()
    {
        var dock = new DockLayout();
        var card = new Card { Layout = dock };
        var footer = new Panel();
        dock.SetDockPosition(footer, DockPosition.Bottom);
        card.Add(footer);

        card.OnThemeChanged();

        Assert.Same(dock, card.Layout);
        Assert.Equal(DockPosition.Bottom, ((DockLayout)card.Layout!).GetDockPosition(footer));
    }

    [Fact]
    public void ThemeChange_KeepsAPaddingTheCallerSet()
    {
        var card = new Card { Padding = new Padding(5) };

        card.OnThemeChanged();

        Assert.Equal(new Padding(5), card.Padding);
    }

    [Fact]
    public void ThemeChange_ReDerivesTheDefaultPadding()
    {
        var card = new Card();
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            card.OnThemeChanged();
            Assert.Equal(ThemeManager.Current.ContainerPadding, card.Padding.Left);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }

    [Fact]
    public void ThemeChange_ReSnapshotsTheDefaultStackGap()
    {
        var card = new Card();
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            card.OnThemeChanged();
            Assert.Equal(ThemeManager.Current.StackGap, Assert.IsType<StackLayout>(card.Layout).Spacing);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }
}
