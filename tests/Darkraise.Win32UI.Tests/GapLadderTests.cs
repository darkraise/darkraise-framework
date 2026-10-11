namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// CL-3: pins the Stack/Grid gap ladders onto the §5 spacing tokens (SpacingXs..Xl at
/// Comfortable density; Density defers to Tokens.StackGap), and the corresponding defaults
/// (Stack Density/12, Inline Sm/8, Grid Md/12). Mirrors BoxTests.Spacing_ResolvesToPadding's
/// shape. Also covers the density re-resolution fix across Stack/Grid/Card (Box's own case
/// lives in BoxTests.cs alongside its existing OnThemeChanged coverage).
/// </summary>
[Collection("ThemeManager")]
public class GapLadderTests
{
    public GapLadderTests() => ThemeManager.Initialize();

    private sealed class RelayoutSpyPanel : Panel
    {
        public int PerformLayoutCallCount;

        public override void PerformLayout()
        {
            PerformLayoutCallCount++;
            base.PerformLayout();
        }
    }

    // ── Ladder pins ──

    [Theory]
    [InlineData(StackGap.None, 0)]
    [InlineData(StackGap.Xs, 4)]
    [InlineData(StackGap.Sm, 8)]
    [InlineData(StackGap.Md, 12)]
    [InlineData(StackGap.Lg, 16)]
    [InlineData(StackGap.Xl, 24)]
    public void Stack_Gap_ResolvesToSpacingTokenLadder(StackGap gap, int expected)
    {
        var stack = new StackPanel { Gap = gap };
        Assert.Equal(expected, ((StackLayout)stack.Layout!).Spacing);
    }

    [Fact]
    public void Stack_Gap_Density_ResolvesStackGapToken()
    {
        var stack = new StackPanel { Gap = StackGap.Density };
        Assert.Equal(ThemeManager.Current.StackGap, ((StackLayout)stack.Layout!).Spacing);
    }

    [Theory]
    [InlineData(Grid.GridGap.None, 0)]
    [InlineData(Grid.GridGap.Xs, 4)]
    [InlineData(Grid.GridGap.Sm, 8)]
    [InlineData(Grid.GridGap.Md, 12)]
    [InlineData(Grid.GridGap.Lg, 16)]
    [InlineData(Grid.GridGap.Xl, 24)]
    public void Grid_Gap_ResolvesToSpacingTokenLadder(Grid.GridGap gap, int expected)
    {
        var grid = new Grid();
        Assert.Equal(expected, grid.ResolveGapForTest(gap));
    }

    [Fact]
    public void Grid_Gap_Density_ResolvesStackGapToken()
    {
        var grid = new Grid();
        Assert.Equal(ThemeManager.Current.StackGap, grid.ResolveGapForTest(Grid.GridGap.Density));
    }

    // ── Defaults (spec: StackPanel Density/12, Inline Sm/8, Grid Md/12) ──

    [Fact]
    public void Stack_DefaultGap_IsDensity_ResolvesTwelve()
    {
        var stack = new StackPanel();
        Assert.Equal(ThemeManager.Current.StackGap, ((StackLayout)stack.Layout!).Spacing);
        Assert.Equal(12, ((StackLayout)stack.Layout!).Spacing);
    }

    [Fact]
    public void Inline_DefaultGap_IsSm_ResolvesEight()
    {
        var inline = new Inline();
        Assert.Equal(8, ((StackLayout)inline.Layout!).Spacing);
    }

    [Fact]
    public void Grid_DefaultGap_IsMd_ResolvesTwelve()
    {
        var grid = new Grid();
        Assert.Equal(12, grid.ResolveGapForTest(Grid.GridGap.Md));
    }

    // ── Density re-resolution (the snapshot-bug class) ──
    // ThemeManager.TokensChanged propagation to a live control happens via the handle-created
    // subscription (Control.CreateHandle/DestroyHandle) and is covered framework-wide elsewhere;
    // the test host creates no real HWNDs, so these drive OnThemeChanged directly, per the
    // Collapsible/AdornedInput idiom.

    [Fact]
    public void Stack_OnThemeChanged_ReResolvesBuiltLayoutGap()
    {
        var stack = new StackPanel { Gap = StackGap.Md };
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            Assert.NotEqual(12, ThemeManager.Current.SpacingMd); // sanity: density actually moves the token
            stack.OnThemeChanged();
            Assert.Equal(ThemeManager.Current.SpacingMd, ((StackLayout)stack.Layout!).Spacing);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }

    [Fact]
    public void Grid_OnThemeChanged_RequestsRelayoutOnHost()
    {
        var host = new RelayoutSpyPanel();
        var grid = new Grid { Gap = Grid.GridGap.Md };
        host.Add(grid); // Add() itself performs one layout pass — reset below.
        host.PerformLayoutCallCount = 0;

        grid.OnThemeChanged();

        Assert.True(host.PerformLayoutCallCount > 0, "OnThemeChanged must request a relayout on the host");
    }

    [Fact]
    public void Card_OnThemeChanged_ReAppliesStackGapToLayout()
    {
        var card = new Card();
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            Assert.NotEqual(12, ThemeManager.Current.StackGap); // sanity: density actually moves the token
            card.OnThemeChanged();
            Assert.Equal(ThemeManager.Current.StackGap, ((StackLayout)card.Layout!).Spacing);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }
}
