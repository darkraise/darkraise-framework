using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class AdjustmentsPanelViewTests
{
    public AdjustmentsPanelViewTests() => ThemeInitializer.Initialize();

    [Fact]
    public void BuildsOneButtonPerTier1Kind()
    {
        var host = new Panel();
        var dispatcher = new CommandDispatcher();

        using var attachment = AdjustmentsPanelView.Attach(host, dispatcher);

        var buttons = AdjustmentsPanelView.ButtonsForTest(host);
        Assert.Equal(AdjustmentDefaults.Tier1.Length, buttons.Count);
    }

    /// <summary>
    /// The panel must route through the dispatcher rather than calling the coordinator directly: routing
    /// around it would give creation a second path with its own placement and selection behaviour, which
    /// is exactly the drift the shared command id exists to prevent.
    /// </summary>
    [Fact]
    public async Task ClickingAButtonInvokesThatKindsCommandId()
    {
        var host = new Panel();
        var dispatcher = new CommandDispatcher();
        var invoked = new List<CommandId>();
        foreach (var kind in AdjustmentDefaults.Tier1)
        {
            var id = AdjustmentCoordinator.CommandFor(kind);
            dispatcher.Register(
                id,
                () =>
                {
                    invoked.Add(id);
                    return Task.CompletedTask;
                }
            );
        }
        using var attachment = AdjustmentsPanelView.Attach(host, dispatcher);

        var curvesButton = Assert.Single(
            AdjustmentsPanelView.ButtonsForTest(host),
            b => b.Name == AdjustmentKind.Curves.ToString()
        );
        curvesButton.Command?.Execute(null);
        await Task.Yield();

        Assert.Equal([AdjustmentCoordinator.CommandFor(AdjustmentKind.Curves)], invoked);
    }

    [Fact]
    public void EveryTileShowsItsKindsGlyphOverItsLabel()
    {
        var host = new Panel();

        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());

        var tiles = AdjustmentsPanelView.ButtonsForTest(host);
        Assert.Equal(AdjustmentDefaults.Tier1.Length, tiles.Count);
        for (int i = 0; i < tiles.Count; i++)
        {
            var kind = AdjustmentDefaults.Tier1[i];
            Assert.Equal(kind.ToString(), tiles[i].Name);
            Assert.Equal(AdjustmentsPanelView.TileLabelFor(kind), tiles[i].Text);
            Assert.Same(EditorGlyphs.For(kind), tiles[i].CustomIcon);
            Assert.Equal(Button.IconPlacement.Above, tiles[i].IconPosition);
        }
    }

    [Fact]
    public void TheLongNamesAreShortened_AndTheRestAreTheKindsNames()
    {
        Assert.Equal("Hue/Sat", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.HueSaturation));
        Assert.Equal("Brightness", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.BrightnessContrast));
        Assert.Equal("Balance", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.ColorBalance));
        Assert.Equal("B&W", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.BlackAndWhite));
        Assert.Equal("Curves", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.Curves));
    }

    [Fact]
    public void AtTheNarrowestColumn_TheTilesFillThreeEqualColumnsOfTheTileHeight()
    {
        var host = new Panel();
        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());
        var tiles = AdjustmentsPanelView.ButtonsForTest(host);
        var grid = (ContainerControl)host.Children.Single();

        var desired = grid.Measure(new Size(PanelRegionView.MinExtentPx, int.MaxValue));
        grid.Layout!.Arrange(grid.Children, new Rectangle(0, 0, PanelRegionView.MinExtentPx, desired.Height), grid.Padding);

        Assert.Equal(3, tiles.Select(t => t.X).Distinct().Count());
        Assert.Single(tiles.Select(t => t.Width).Distinct());
        Assert.All(tiles, t => Assert.Equal(EditorMetrics.AdjustmentTileHeight, t.Height));
    }
}
