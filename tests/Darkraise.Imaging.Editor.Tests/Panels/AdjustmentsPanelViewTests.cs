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
    public void EveryButtonIsLabelledWithItsKind()
    {
        var host = new Panel();
        var dispatcher = new CommandDispatcher();

        using var attachment = AdjustmentsPanelView.Attach(host, dispatcher);

        var buttons = AdjustmentsPanelView.ButtonsForTest(host);
        foreach (var kind in AdjustmentDefaults.Tier1)
            Assert.Contains(buttons, b => b.Text == AdjustmentDefaults.NameFor(kind));
    }

    [Fact]
    public void AtTheNarrowestColumnEveryButtonIsAsWideAsItsLabel()
    {
        var host = new Panel();
        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());
        var buttons = AdjustmentsPanelView.ButtonsForTest(host);
        var wanted = buttons.ToDictionary(b => b, b => b.Measure(new Size(int.MaxValue, int.MaxValue)).Width);
        var container = (ContainerControl)host.Children.Single();

        container.Measure(new Size(PanelRegionView.MinExtentPx, int.MaxValue));
        container.Layout!.Arrange(container.Children, new Rectangle(0, 0, PanelRegionView.MinExtentPx, 400), container.Padding);

        foreach (var (button, width) in wanted)
            Assert.True(button.Width >= width, $"'{button.Text}' is {button.Width} px wide and wants {width}");
    }
}
