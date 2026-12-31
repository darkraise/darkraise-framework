using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// What a screen reader is told without the focus moving, and whether something open over the window has the keys.
[Collection("ThemeManager")]
public sealed class AnnouncementTests : IDisposable
{
    private readonly Func<bool> _listening = AutomationEvents.ClientsAreListening;
    private readonly Window _window = new();
    private readonly List<string> _heard = [];

    public AnnouncementTests()
    {
        ThemeManager.Initialize();
        _window.AttachInputForHostTest();
        AutomationEvents.ClientsAreListening = () => true;
        AutomationEvents.Announced = (control, text) =>
        {
            if (control.OwnerWindow == _window)
                _heard.Add(text);
        };
    }

    public void Dispose()
    {
        AutomationEvents.ClientsAreListening = _listening;
        AutomationEvents.Announced = null;
        _window.Dispose();
    }

    private T Add<T>(T control)
        where T : Control
    {
        AutomationEvents.ClientsAreListening = () => false;
        _window.Add(control);
        AutomationEvents.ClientsAreListening = () => true;
        return control;
    }

    [Fact]
    public void ABannerSpeaksWhenItAppearsAndWhenItsTextChanges()
    {
        Banner banner = Add(new Banner { Visible = false });
        banner.Text = "Hidden";
        Assert.Empty(_heard);
        banner.Text = "Save this file?";
        banner.Visible = true;
        banner.Visible = true;
        banner.Text = "Open this program?";
        banner.Text = "";
        Assert.Equal(["Save this file?", "Open this program?"], _heard);

        banner.Parent!.Visible = false;
        banner.Text = "Behind";
        banner.Parent.Visible = true;
        Assert.Equal(2, _heard.Count);
    }

    [Fact]
    public void AListSpeaksItsChoiceOnlyWhileItHasTheFocus()
    {
        ListBox list = Add(new ListBox());
        list.Items.AddRange(["One", "Two"]);
        list.SelectedIndex = 0;
        Assert.Empty(_heard);

        AutomationEvents.ClientsAreListening = () => false;
        _window.SetFocus(list);
        AutomationEvents.ClientsAreListening = () => true;
        list.SelectedIndex = 1;
        list.SelectedIndex = -1;
        Assert.Equal(["Two"], _heard);
    }

    [Fact]
    public void NobodyIsToldWithoutAScreenReaderOrOutsideAWindow()
    {
        new Label().Announce("alone");
        Label label = Add(new Label());
        AutomationEvents.ClientsAreListening = () => false;
        label.Announce("unheard");
        Assert.Empty(_heard);
    }

    [Fact]
    public void AnOpenPopoverHasTheKeysAndATooltipHasNot()
    {
        Button button = Add(new Button());
        AutomationEvents.ClientsAreListening = () => false;
        Assert.False(_window.HasOpenOverlay);

        using var tooltip = new Tooltip { Target = button, Text = "About" };
        _window.InputRouter!.PushOverlay(tooltip);
        Assert.False(_window.HasOpenOverlay);
        _window.InputRouter.PopOverlay(tooltip);

        using var popover = new Popover
        {
            Target = button,
            HwndFreeOpenForTest = true,
            Content = new Label { Text = "x" },
        };
        _window.InputRouter.PushOverlay(popover);
        Assert.True(_window.HasOpenOverlay);
        _window.InputRouter.PopOverlay(popover);
        Assert.False(_window.HasOpenOverlay);
    }
}
