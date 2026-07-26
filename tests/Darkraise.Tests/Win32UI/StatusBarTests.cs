namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class StatusBarTests
{
    public StatusBarTests() => ThemeManager.Initialize();

    [Fact]
    public void Construction_UsesTheDocCanonicalRecipe()
    {
        var bar = new StatusBar();

        Assert.Equal(ThemeManager.Current.CellSm, bar.Height);
        Assert.Equal(SurfaceLevel.Header, bar.Surface);
        Assert.Equal(new BorderThickness(0, 1, 0, 0), bar.BorderThickness);
        Assert.Equal(ThemeManager.Current.SpacingSm, bar.Padding.Left);
        Assert.Equal(ThemeManager.Current.SpacingSm, bar.Padding.Right);
        Assert.Equal(0, bar.Padding.Vertical);
    }

    [Fact]
    public void BorderColor_ReresolvesOnALiveThemeFlip()
    {
        // The top hairline must not bake a Color at construction: setting Control.BorderColor stores a
        // concrete value that is re-applied verbatim forever, so a live View-menu theme flip would leave
        // the old theme's hairline behind.
        try
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
            var bar = new StatusBar();
            var darkBorder = bar.CurrentBoxStyle.BorderColor;

            ThemeManager.SetTheme(AppTheme.Light);
            bar.OnThemeChanged();

            Assert.NotEqual(darkBorder, bar.CurrentBoxStyle.BorderColor);
            Assert.Equal(ThemeManager.Current.BorderSubtle, bar.CurrentBoxStyle.BorderColor);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void BorderColor_IsBorderSubtle_NotThePlainPanelBorder()
    {
        // Guards the fallback the control must NOT take: with only BorderThickness set, Control's
        // universal override resolves BorderColor to Tokens.Border, one step too strong for the bar.
        var bar = new StatusBar();

        Assert.Equal(ThemeManager.Current.BorderSubtle, bar.CurrentBoxStyle.BorderColor);
        Assert.NotEqual(ThemeManager.Current.Border, bar.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Height_AndPadding_FollowADensitySwitch()
    {
        try
        {
            ThemeManager.SetDensity(Density.Comfortable);
            var bar = new StatusBar();
            int comfortableHeight = bar.Height;
            int comfortablePadding = bar.Padding.Left;

            ThemeManager.SetDensity(Density.Compact);
            bar.OnThemeChanged();

            // Precondition: the tokens really did move, otherwise the assertions below are vacuous.
            Assert.NotEqual(comfortableHeight, ThemeManager.Current.CellSm);
            Assert.NotEqual(comfortablePadding, ThemeManager.Current.SpacingSm);
            Assert.Equal(ThemeManager.Current.CellSm, bar.Height);
            Assert.Equal(ThemeManager.Current.SpacingSm, bar.Padding.Left);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Message_DefaultsToReady()
    {
        Assert.Equal("Ready", new StatusBar().Message);
    }

    [Fact]
    public void Message_RoundTrips()
    {
        var bar = new StatusBar { Message = "Indexing 3,204 files…" };

        Assert.Equal("Indexing 3,204 files…", bar.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Message_NeverGoesBlank(string? blank)
    {
        var bar = new StatusBar { Message = "Saved" };

        bar.Message = blank!;

        Assert.Equal("Ready", bar.Message);
    }

    [Fact]
    public void AddCell_AppendsToCellsInOrder()
    {
        var bar = new StatusBar();
        var first = StatusBar.TextCell("Ln 42, Col 8");
        var second = StatusBar.MonoCell("UTF-8");

        bar.AddCell(first);
        bar.AddCell(second);

        Assert.Equal([first, second], bar.Cells);
    }

    [Fact]
    public void Cells_ExcludesTheMessageZone()
    {
        // Cells projects the TRAILING zone, not the bar's own children — the message zone and the
        // cell row are both direct children of the bar, so a naive projection would report the wrong set.
        var bar = new StatusBar();
        var cell = StatusBar.TextCell("120%");

        bar.AddCell(cell);

        Assert.Equal(cell, Assert.Single(bar.Cells));
        Assert.DoesNotContain(cell, bar.Children);
    }

    [Fact]
    public void TextCell_IsSmallAndMuted()
    {
        var cell = StatusBar.TextCell("main");

        Assert.False(cell.Mono);
        Assert.Equal(FontSize.Sm, cell.FontSizeKind);
        Assert.Equal(ThemeColor.Muted, cell.TextColor);
    }

    [Fact]
    public void MonoCell_RendersInTheMonoFace()
    {
        var cell = StatusBar.MonoCell("Ln 42, Col 8");

        Assert.True(cell.Mono);
        Assert.Equal(FontSize.Sm, cell.FontSizeKind);
        Assert.Equal(ThemeColor.Muted, cell.TextColor);
    }

    [Fact]
    public void Arrange_FlexesTheMessageZone_AndRightAlignsTheCells()
    {
        var bar = new StatusBar { Message = "Ready" };
        var cell = StatusBar.TextCell("UTF-8");
        bar.AddCell(cell);
        bar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(bar);

        bar.ArrangeOverride(new Rectangle(0, 0, 400, ThemeManager.Current.CellSm));

        // Two zones only, message LAST — DockLayout's LastChildFill is what makes the message flex.
        Assert.Equal(2, bar.Children.Count);
        var cellRow = bar.Children[0];
        var messageZone = bar.Children[1];
        int pad = ThemeManager.Current.SpacingSm;
        Assert.True(cellRow.Width > 0, "the trailing cell row must measure to its intrinsic width");
        Assert.Equal(400 - pad - cellRow.Width, cellRow.X);
        Assert.Equal(pad, messageZone.X);
        Assert.Equal(400 - 2 * pad - cellRow.Width, messageZone.Width);
    }
}
