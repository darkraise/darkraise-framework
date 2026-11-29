namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A page-wide chord (Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1..9) pressed on a control inside a page switches tabs and takes
/// that page away, so focus must follow into the newly active page (§10: focus is never lost) — or onto the strip when
/// that page has nothing to focus — where the next chord can keep cycling. The chords read Ctrl and Shift through
/// <see cref="InputState.KeyDownOverrideForTest"/>, which is process-wide, hence the collection.
/// </summary>
[Collection("LiveInputState")]
public class TabControlChordFocusTests
{
    private const int VkTab = 0x09;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkOne = 0x31;
    private const int VkThree = 0x33;

    public TabControlChordFocusTests() => ThemeManager.Initialize();

    private sealed record Rig(InputRouter Router, TabControl Tabs, Button WindowButton, CheckBox ElementCheck, TextBox ImageBox);

    private static Rig Wire(
        TabContentAnimation animation = TabContentAnimation.None,
        bool emptyImagePage = false,
        bool closable = false
    )
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var windowButton = new Button { Text = "Pick" };
        var windowPage = new Panel();
        windowPage.Add(windowButton);

        var elementCheck = new CheckBox { Text = "Name" };
        var elementPage = new Panel();
        elementPage.Add(elementCheck);
        elementPage.Add(new Button { Text = "Test" });

        var imageBox = new TextBox { Text = "template" };
        var imagePage = new Panel();
        if (!emptyImagePage)
            imagePage.Add(imageBox);

        var tabs = new TabControl
        {
            Width = 800,
            Height = 600,
            ContentAnimation = animation,
        };
        tabs.AddTab(new TabItem("Window", windowPage) { IsClosable = closable });
        tabs.AddTab(new TabItem("Element", elementPage) { IsClosable = closable });
        tabs.AddTab(new TabItem("Image", imagePage) { IsClosable = closable });
        tabs.ActiveTabIndex = 1;
        window.Add(tabs);
        window.SimulateHandleCreatedForTest();
        return new Rig(router, tabs, windowButton, elementCheck, imageBox);
    }

    private static bool Chord(InputRouter router, int keyCode, bool shift = false)
    {
        InputState.KeyDownOverrideForTest = key => key == VkControl || (shift && key == VkShift);
        try
        {
            return router.HandleKeyDown(keyCode);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    [Theory]
    [InlineData(TabContentAnimation.None)]
    [InlineData(TabContentAnimation.Fade)]
    public void CtrlTab_OnAControlInAPage_FocusesTheNextPage(TabContentAnimation animation)
    {
        var rig = Wire(animation);
        rig.Router.SetFocus(rig.ElementCheck, focusVisible: true);

        Assert.True(Chord(rig.Router, VkTab));

        Assert.Equal(2, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.ImageBox, rig.Router.FocusedControl);
        Assert.True(rig.ImageBox.IsFocusVisible);
    }

    [Fact]
    public void CtrlShiftTab_OnAControlInAPage_FocusesThePreviousPage()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.ElementCheck, focusVisible: true);

        Assert.True(Chord(rig.Router, VkTab, shift: true));

        Assert.Equal(0, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.WindowButton, rig.Router.FocusedControl);
        Assert.True(rig.WindowButton.IsFocusVisible);
    }

    [Theory]
    [InlineData(VkOne, 0)]
    [InlineData(VkThree, 2)]
    public void CtrlDigit_OnAControlInAPage_FocusesTheChosenPage(int keyCode, int expected)
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.ElementCheck, focusVisible: true);

        Assert.True(Chord(rig.Router, keyCode));

        Assert.Equal(expected, rig.Tabs.ActiveTabIndex);
        Control target = expected == 0 ? rig.WindowButton : rig.ImageBox;
        Assert.Same(target, rig.Router.FocusedControl);
    }

    [Fact]
    public void ASecondChord_FromTheNewPage_KeepsCycling()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.ElementCheck, focusVisible: true);

        Chord(rig.Router, VkTab);
        Assert.True(Chord(rig.Router, VkTab));
        Assert.Equal(0, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.WindowButton, rig.Router.FocusedControl);

        Assert.True(Chord(rig.Router, VkTab, shift: true));
        Assert.Equal(2, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.ImageBox, rig.Router.FocusedControl);

        Assert.True(Chord(rig.Router, VkOne + 1));
        Assert.Equal(1, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.ElementCheck, rig.Router.FocusedControl);
    }

    [Fact]
    public void ACtrlTab_IntoAPageWithNothingToFocus_FocusesTheStrip()
    {
        var rig = Wire(emptyImagePage: true);
        rig.Router.SetFocus(rig.ElementCheck, focusVisible: true);

        Chord(rig.Router, VkTab);

        Assert.Equal(2, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);
        Assert.True(rig.Tabs.IsFocusVisible);

        Assert.True(Chord(rig.Router, VkTab));
        Assert.Equal(0, rig.Tabs.ActiveTabIndex);
    }

    [Fact]
    public void CtrlW_OnAControlInAPage_FocusesTheNeighbourPage()
    {
        var rig = Wire(closable: true);
        rig.Router.SetFocus(rig.ElementCheck, focusVisible: true);

        Assert.True(Chord(rig.Router, 0x57)); // W

        Assert.Equal("Window", rig.Tabs.ActiveTab!.Header);
        Assert.Same(rig.WindowButton, rig.Router.FocusedControl);
    }

    [Fact]
    public void CtrlTab_OnTheFocusedStrip_KeepsFocusOnTheStrip()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.Tabs, focusVisible: true);

        Assert.True(Chord(rig.Router, VkTab));

        Assert.Equal(2, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.Tabs, rig.Router.FocusedControl);
    }
}
