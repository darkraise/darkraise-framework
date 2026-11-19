namespace Darkraise.Win32UI.Tests;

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

    // ── Leading zone ──

    [Fact]
    public void Leading_ReplacesTheMessageLabel()
    {
        var bar = new StatusBar { Message = "Ready" };
        var zone = (ContainerControl)bar.Children[1];
        Assert.Single(zone.Children); // precondition: the zone holds nothing but the message label
        var rich = StatusBar.TextCell("12 users");

        bar.Leading = rich;

        Assert.Same(rich, bar.Leading);
        Assert.Same(rich, Assert.Single(zone.Children));
    }

    [Fact]
    public void Leading_GoesIntoTheZone_NotTheBarItself()
    {
        // A third direct child would land after the message zone and steal DockLayout's LastChildFill.
        var bar = new StatusBar();
        var rich = StatusBar.TextCell("12 users");

        bar.Leading = rich;

        Assert.Equal(2, bar.Children.Count);
        Assert.DoesNotContain(rich, bar.Children);
    }

    [Fact]
    public void Leading_ClearedRestoresTheSameMessageLabel()
    {
        var bar = new StatusBar { Message = "Saved" };
        var zone = (ContainerControl)bar.Children[1];
        var label = Assert.Single(zone.Children);

        bar.Leading = StatusBar.TextCell("12 users");
        bar.Leading = null;

        Assert.Null(bar.Leading);
        // The same instance, not a rebuilt one: Remove() disposes, which would drop the message text.
        Assert.Same(label, Assert.Single(zone.Children));
        Assert.False(label.IsDisposed);
        Assert.Equal("Saved", bar.Message);
    }

    [Fact]
    public void Leading_SwappedDoesNotDisposeTheOldContent()
    {
        var bar = new StatusBar();
        var first = StatusBar.TextCell("12 users");
        bar.Leading = first;
        Assert.Same(first, bar.Leading); // precondition: it really was installed before the swap

        bar.Leading = StatusBar.TextCell("13 users");

        Assert.False(first.IsDisposed);
    }

    [Fact]
    public void Dispose_WithLeadingSet_AlsoDisposesTheDetachedMessageLabel()
    {
        // Setting Leading detaches the resting message label from the tree (it stays alive only via
        // the bar's own field), so window-destroy disposal — which only walks in-tree children — would
        // otherwise never reach it and leak an armed NativeWindow finalizer.
        var bar = new StatusBar { Message = "Saved" };
        var zone = (ContainerControl)bar.Children[1];
        var label = Assert.Single(zone.Children); // precondition: the label starts in the zone

        bar.Leading = StatusBar.TextCell("12 users");
        bar.Dispose();

        Assert.True(label.IsDisposed);
    }

    // ── Zone separation ──

    [Fact]
    public void Zones_AreSeparatedByAtLeastSpacingLg()
    {
        var bar = new StatusBar { Message = "Ready" };
        var cell = StatusBar.TextCell("UTF-8");
        bar.AddCell(cell);
        bar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(bar);

        bar.ArrangeOverride(new Rectangle(0, 0, 400, ThemeManager.Current.CellSm));

        var cellRow = bar.Children[0];
        var messageZone = bar.Children[1];
        // The two zones abut in the dock, so the gap can only come out of the trailing row's own inset.
        Assert.Equal(cellRow.X, messageZone.X + messageZone.Width);
        // A nested container arranges its children in LOCAL coordinates, so the cell's X IS its inset
        // inside the trailing row — the visible distance from where the leading zone ends.
        Assert.Equal(ThemeManager.Current.SpacingLg, cell.X);
    }

    [Fact]
    public void ALongMessage_StaysInsideItsZone_ClearOfTheCells()
    {
        var bar = new StatusBar { Message = new string('x', 300) };
        bar.AddCell(StatusBar.TextCell("Agent ready"));
        bar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(bar);

        bar.ArrangeOverride(new Rectangle(0, 0, 400, ThemeManager.Current.CellSm));

        var messageZone = (ContainerControl)bar.Children[1];
        var message = messageZone.Children.Single();
        Assert.True(message.X + message.Width <= messageZone.Width, $"{message.X}+{message.Width} of {messageZone.Width}");
    }

    [Fact]
    public void ZoneSeparation_FollowsADensitySwitch()
    {
        try
        {
            ThemeManager.SetDensity(Density.Comfortable);
            var bar = new StatusBar();
            int comfortable = bar.Children[0].Padding.Left;

            ThemeManager.SetDensity(Density.Compact);
            bar.OnThemeChanged();

            // Precondition: the token really moved, otherwise the assertion below is vacuous.
            Assert.NotEqual(comfortable, ThemeManager.Current.SpacingLg);
            Assert.Equal(ThemeManager.Current.SpacingLg, bar.Children[0].Padding.Left);
        }
        finally
        {
            ThemeManager.Initialize();
        }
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

    // ── Tone ──

    [Fact]
    public void Tone_DefaultsToNeutral_WithTheHairline()
    {
        var bar = new StatusBar();

        Assert.Equal(StatusBarTone.Neutral, bar.Tone);
        Assert.Equal(new BorderThickness(0, 1, 0, 0), bar.BorderThickness);
    }

    [Fact]
    public void AccentTone_FillsWithThePrimaryBase_AndDropsTheHairline()
    {
        var bar = new StatusBar { Tone = StatusBarTone.Accent };

        Assert.Equal(ThemeManager.Current.Primary.Base, bar.CurrentBoxStyle.Background);
        Assert.Equal(new BorderThickness(0, 0, 0, 0), bar.BorderThickness);
    }

    [Fact]
    public void BackToNeutral_RestoresTheHeaderRecipe()
    {
        var bar = new StatusBar { Tone = StatusBarTone.Accent };
        bar.Tone = StatusBarTone.Neutral;

        Assert.Equal(new BorderThickness(0, 1, 0, 0), bar.BorderThickness);
        Assert.NotEqual(ThemeManager.Current.Primary.Base, bar.CurrentBoxStyle.Background);
    }

    [Fact]
    public void AccentTone_FollowsALiveAccentChange()
    {
        try
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
            var bar = new StatusBar { Tone = StatusBarTone.Accent };
            var blue = bar.CurrentBoxStyle.Background;

            ThemeManager.SetAccent(AccentPreset.Orange);
            bar.OnThemeChanged();

            Assert.NotEqual(blue, bar.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.Primary.Base, bar.CurrentBoxStyle.Background);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void ToneChange_RestylesItemsAlreadyInTheBar()
    {
        var bar = new StatusBar();
        var item = new StatusBarItem { Text = "Game", Prominent = true };
        bar.AddCell(item);
        Assert.Equal(ThemeManager.Current.Surface2, item.CurrentBoxStyle.Background);

        bar.Tone = StatusBarTone.Accent;

        Assert.Equal(ThemeManager.Current.Primary.Pressed, item.CurrentBoxStyle.Background);
    }

    [Fact]
    public void RefreshItemStyles_CatchesAnItemThatWasAwayDuringAToneChange()
    {
        var bar = new StatusBar();
        var host = new Panel();
        var item = new StatusBarItem { Text = "Game", Prominent = true };
        host.Add(item);
        bar.AddCell(host);
        host.Detach(item);
        bar.Tone = StatusBarTone.Accent;
        host.Add(item);

        bar.RefreshItemStyles();

        Assert.Equal(ThemeManager.Current.Primary.Pressed, item.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Leading_RestylesTheItemsItBrings()
    {
        var bar = new StatusBar { Tone = StatusBarTone.Accent };
        var item = new StatusBarItem { Text = "Game", Prominent = true };
        _ = item.CurrentBoxStyle; // resolved while detached: neutral

        bar.Leading = item;

        Assert.Equal(ThemeManager.Current.Primary.Pressed, item.CurrentBoxStyle.Background);
    }
}
