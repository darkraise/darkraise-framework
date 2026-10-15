namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A control that keeps Tab can let Shift+Tab move focus back out of it (editor redesign spec §5.3): the router asks
/// <see cref="Control.WantsShiftTabKey"/> for Shift+Tab and <see cref="Control.WantsTabKey"/> for Tab. The default
/// follows <see cref="Control.WantsTabKey"/>, which is how every control behaved before the property existed.
/// </summary>
[Collection("ThemeManager")]
public class WantsShiftTabKeyTests
{
    public WantsShiftTabKeyTests() => ThemeManager.Initialize();

    private const int VK_TAB = 0x09;

    private sealed class TabKeeper : Control
    {
        public TabKeeper() => Focusable = true;

        /// <summary>Null keeps the base default, which follows <see cref="WantsTabKey"/>.</summary>
        public bool? KeepsShiftTab { get; init; }

        public List<int> Keys { get; } = [];

        protected internal override bool WantsTabKey => true;

        protected internal override bool WantsShiftTabKey => KeepsShiftTab ?? base.WantsShiftTabKey;

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return true;
        }
    }

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private static (InputRouter Router, TabKeeper Keeper, FocusProbe Other) Scope(bool? keepsShiftTab)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var scope = new ContainerControl { OwnerWindow = window, IsVisualNode = true };
        var keeper = new TabKeeper { KeepsShiftTab = keepsShiftTab };
        var other = new FocusProbe();
        scope.Add(keeper);
        scope.Add(other);
        router.PushFocusScope(scope); // the first focusable, the keeper, takes focus
        return (router, keeper, other);
    }

    [Fact]
    public void PlainTab_GoesToAControlThatKeepsIt()
    {
        var (router, keeper, _) = Scope(keepsShiftTab: false);

        Assert.True(router.HandleTabKey(ctrl: false, shift: false));

        Assert.Equal([VK_TAB], keeper.Keys);
        Assert.Same(keeper, router.FocusedControl);
    }

    [Fact]
    public void ShiftTab_MovesFocus_WhenTheControlLetsItGo()
    {
        var (router, keeper, other) = Scope(keepsShiftTab: false);

        Assert.True(router.HandleTabKey(ctrl: false, shift: true));

        Assert.Empty(keeper.Keys);
        Assert.Same(other, router.FocusedControl); // Shift+Tab from the first focusable wraps to the last
    }

    [Fact]
    public void ByDefault_ShiftTabFollowsTab_AsBeforeThePropertyExisted()
    {
        var (router, keeper, _) = Scope(keepsShiftTab: null);

        Assert.True(router.HandleTabKey(ctrl: false, shift: true));

        Assert.Equal([VK_TAB], keeper.Keys);
        Assert.Same(keeper, router.FocusedControl);
    }

    [Fact]
    public void CtrlTab_IsNeverClaimed()
    {
        var (router, keeper, _) = Scope(keepsShiftTab: true);

        Assert.False(router.HandleTabKey(ctrl: true, shift: false));
        Assert.False(router.HandleTabKey(ctrl: true, shift: true));

        Assert.Empty(keeper.Keys);
    }

    [Fact]
    public void AControlThatDoesNotKeepTab_DoesNotKeepShiftTab()
    {
        var plain = new FocusProbe();

        Assert.False(plain.WantsShiftTabKey);
    }
}
