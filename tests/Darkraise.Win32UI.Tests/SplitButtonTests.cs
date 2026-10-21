namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SplitButtonTests
{
    public SplitButtonTests() => ThemeManager.Initialize();

    private static SplitButton Make()
    {
        var split = new SplitButton { Text = "Save" };
        split.Menu.HwndFreeOpenForTest = true;
        split.Menu.AddItem("Save as…", null, () => { });
        return split;
    }

    [Fact]
    public void DisposingDisposesTheMenuAndTheChevronTooltip()
    {
        var split = Make();
        var tooltip = split.ChevronTooltipForTest;

        split.Dispose();

        Assert.True(split.Menu.IsDisposed);
        Assert.True(tooltip.IsDisposed);
    }

    [Fact]
    public void TheActionRaisesClickWithoutOpeningTheMenu()
    {
        int clicked = 0;
        var split = Make();
        split.Click += () => clicked++;

        split.ActionForTest.PerformClick();

        Assert.Equal(1, clicked);
        Assert.False(split.Menu.IsOpen);
    }

    [Fact]
    public void TheChevronOpensTheMenuAnchoredToTheWholeControl()
    {
        var split = Make();

        split.ChevronForTest.PerformClick();

        Assert.True(split.Menu.IsOpen);
        Assert.Same(split, split.Menu.Target);
        Assert.Equal(PopoverPlacement.BottomEnd, split.Menu.Placement);
        Assert.False(split.Menu.AttachTriggerEvents);
    }

    [Fact]
    public void TheChevronRaisesNoClick()
    {
        int clicked = 0;
        var split = Make();
        split.Click += () => clicked++;

        split.ChevronForTest.PerformClick();

        Assert.True(split.Menu.IsOpen);
        Assert.Equal(0, clicked);
    }

    [Fact]
    public void ABusyActionRaisesNoClick()
    {
        int clicked = 0;
        var split = Make();
        split.Click += () => clicked++;
        split.IsBusy = true;

        split.ActionForTest.PerformClick();

        Assert.Equal(0, clicked);
    }

    [Fact]
    public void TheChevronHoldsItsPressedFillWhileTheMenuIsOpen()
    {
        var split = Make();

        split.ChevronForTest.PerformClick();
        Assert.True(split.ChevronForTest.HoldsPressed);

        split.Menu.IsOpen = false;
        Assert.False(split.ChevronForTest.HoldsPressed);
    }

    [Theory]
    [InlineData(VirtualKeys.Down)]
    [InlineData(VirtualKeys.AltDown)]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Space)]
    public void ChevronKeysOpenTheMenu(int key)
    {
        var split = Make();

        Assert.True(split.ChevronForTest.OnKeyDown(key));

        Assert.True(split.Menu.IsOpen);
    }

    [Fact]
    public void BusyAffectsOnlyTheAction()
    {
        var split = Make();

        split.IsBusy = true;

        Assert.True(split.ActionForTest.IsBusy);
        Assert.False(split.ChevronForTest.IsBusy);
    }

    [Fact]
    public void DisablingDisablesBothSegmentsAndBack()
    {
        var split = Make();

        split.Enabled = false;
        Assert.False(split.ActionForTest.Enabled);
        Assert.False(split.ChevronForTest.Enabled);

        split.Enabled = true;
        Assert.True(split.ActionForTest.Enabled);
        Assert.True(split.ChevronForTest.Enabled);
    }

    [Fact]
    public void DisabledDoesNotOpenTheMenu()
    {
        var split = Make();
        split.Enabled = false;

        split.OpenMenu(keyboard: false);

        Assert.False(split.Menu.IsOpen);
    }

    [Fact]
    public void DisablingWhileOpenClosesTheMenuAndClearsThePressedLatch()
    {
        var split = Make();
        split.ChevronForTest.PerformClick();

        split.Enabled = false;

        Assert.False(split.Menu.IsOpen);
        Assert.False(split.ChevronForTest.HoldsPressed);
    }

    [Fact]
    public void DisablingAKeyboardOpenedSplitDoesNotFocusTheDisabledChevron()
    {
        var window = new Window { IsVisualNode = true };
        var split = Make();
        window.Add(split);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        split.OpenMenu(keyboard: true);

        split.Enabled = false;

        Assert.False(split.Menu.IsOpen);
        Assert.NotSame(split.ChevronForTest, router.FocusedControl);
    }

    [Theory]
    [InlineData(SplitButtonVariant.Primary, ButtonVariant.Primary)]
    [InlineData(SplitButtonVariant.Secondary, ButtonVariant.Secondary)]
    public void TheVariantAppliesToBothSegments(SplitButtonVariant variant, ButtonVariant expected)
    {
        var split = new SplitButton { Variant = variant };

        Assert.Equal(expected, split.ActionForTest.Variant);
        Assert.Equal(expected, split.ChevronForTest.Variant);
    }

    [Fact]
    public void TheChevronIsSquareAtEverySize()
    {
        var split = new SplitButton { Size = ButtonSize.Lg };

        Assert.Equal(ThemeManager.Current.CellLg, split.ChevronForTest.Width);
        split.Size = ButtonSize.Sm;
        Assert.Equal(ThemeManager.Current.CellSm, split.ChevronForTest.Width);
    }

    [Fact]
    public void BothSegmentsAreTabStops()
    {
        var split = Make();

        Assert.True(split.ActionForTest.Focusable);
        Assert.True(split.ChevronForTest.Focusable);
    }

    [Fact]
    public void TheChevronTooltipIsSettable()
    {
        var split = new SplitButton { ChevronTooltip = "More save options" };

        Assert.Equal("More save options", split.ChevronTooltip);
    }

    [Fact]
    public void ANullChevronTooltipIsStoredAsEmptyText()
    {
        var split = new SplitButton { ChevronTooltip = "More save options" };

        split.ChevronTooltip = null!;

        Assert.Equal("", split.ChevronTooltip);
        Assert.Equal("", split.ChevronTooltipForTest.Text);
    }
}
