using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The panel column's resize grip is docked beside its content; the inset keeps the panels' first pixels off it.
/// </summary>
[Collection("ThemeManager")]
public sealed class PanelRegionInsetTests
{
    [Fact]
    public void EveryPanelGroupStartsAnInsetRightOfTheGrip()
    {
        var region = PanelRegionView.Build();
        var pane = region.Pane;
        pane.Measure(new Size(PanelRegionView.DefaultExtentPx, 800));
        pane.Layout!.Arrange(pane.Children, new Rectangle(0, 0, PanelRegionView.DefaultExtentPx, 800), pane.Padding);
        var scroll = pane.Children.OfType<ScrollViewer>().Single();
        // The grip type is internal to Win32UI; it is the pane's one other child.
        var grip = pane.Children.Single(c => c is not ScrollViewer);
        Assert.True(scroll.X >= grip.X + grip.Width, $"the content starts at {scroll.X}, the grip ends at {grip.X + grip.Width}");

        var groups = region.Groups;
        groups.Measure(new Size(scroll.Width, int.MaxValue));
        groups.Layout!.Arrange(groups.Children, new Rectangle(0, 0, scroll.Width, 2000), groups.Padding);

        foreach (var group in groups.Children.Where(c => c.Visible))
            Assert.True(group.X >= ThemeManager.Current.SpacingSm, $"a panel group starts {group.X} px from the column's edge");
    }
}
