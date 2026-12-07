namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A menubar opened by a click takes focus only for the life of its menu (navigation.md MenuBar, Keyboard &amp;
/// accessibility): running a command, an outside click, a click on the open title, Alt/F10 or Esc from the bar gives
/// focus back to the control that had it, with the ring only when a key ended the menu. The Alt/F10 path is unchanged.
/// </summary>
[Collection("ThemeManager")]
public class MenuBarMouseFocusTests
{
    public MenuBarMouseFocusTests() => ThemeManager.Initialize();

    private const int Alt = 0x12;

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private sealed record Rig(Window Window, Menu Menu, FocusProbe Field, FocusProbe Other, InputRouter Router)
    {
        public Control? FocusedWhenRun { get; set; }
    }

    private static Rig Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var menu = new Menu { Width = 400, Height = 32 };
        Rig? rig = null;
        foreach (var title in new[] { "File", "Edit", "View" })
        {
            var top = new MenuItem { Text = title };
            top.Children.Add(
                new MenuItem
                {
                    Text = "Item",
                    Command = new Darkraise.Mvvm.RelayCommand(() => rig!.FocusedWhenRun = rig.Router.FocusedControl),
                }
            );
            menu.Items.Add(top);
        }
        menu.Items.Add(
            new MenuItem
            {
                Text = "Go",
                Command = new Darkraise.Mvvm.RelayCommand(() => rig!.FocusedWhenRun = rig.Router.FocusedControl),
            }
        );
        var field = new FocusProbe { Width = 100, Height = 30 };
        var other = new FocusProbe { Width = 100, Height = 30 };
        foreach (var control in new Control[] { menu, field, other })
        {
            window.Add(control);
            control.OwnerWindow = window;
            control.IsVisualNode = true;
        }
        menu.ArrangeOverride(new Rectangle(0, 0, 400, 32));
        field.ArrangeOverride(new Rectangle(0, 100, 100, 30));
        other.ArrangeOverride(new Rectangle(0, 200, 100, 30));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        rig = new Rig(window, menu, field, other, router);
        router.SetFocus(field, focusVisible: true);
        return rig;
    }

    private static void Click(Rig rig, int index)
    {
        int x = 0;
        for (int i = 0; i < index; i++)
            x += rig.Menu.GetItemWidthForTest(rig.Menu.Items[i].Text);
        x += rig.Menu.GetItemWidthForTest(rig.Menu.Items[index].Text) / 2;
        var before = rig.Menu.OpenPopupForTest;
        rig.Router.HandleMouseDown(MouseButton.Left, x, 16);
        rig.Router.HandleMouseUp(MouseButton.Left, x, 16);
        // A popup registers with the router when its HWND shows, which a test's hostless menu never creates.
        if (rig.Menu.OpenPopupForTest is { } popup && !ReferenceEquals(popup, before))
            rig.Router.PushOverlay(popup);
    }

    private static void TapAlt(InputRouter router)
    {
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);
        router.HandleSystemKeyUp(Alt);
    }

    [Fact]
    public void MouseCommand_RunsWithFocusBackOnTheField_AndNoRing()
    {
        var rig = Wire();
        Click(rig, 2);
        Assert.True(rig.Menu.IsDropdownOpenForTest);

        rig.Menu.OpenPopupForTest!.ActivateIndexForTest(0);

        Assert.Same(rig.Field, rig.FocusedWhenRun);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.False(rig.Field.IsFocusVisible);
        Assert.False(rig.Menu.IsFocusVisible);
        Assert.False(rig.Router.IsMenuBarActive);
    }

    [Fact]
    public void MouseOpen_KeyboardCommand_GivesFocusBackWithTheRing()
    {
        var rig = Wire();
        Click(rig, 2);
        rig.Router.HandleKeyDown(VirtualKeys.Down);

        rig.Router.HandleKeyDown(VirtualKeys.Return);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.Same(rig.Field, rig.FocusedWhenRun);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.True(rig.Field.IsFocusVisible);
    }

    [Fact]
    public void MouseOpen_OutsideDismiss_GivesFocusBack()
    {
        var rig = Wire();
        Click(rig, 0);

        rig.Menu.OpenPopupForTest!.DismissForTest();

        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.False(rig.Field.IsFocusVisible);
        Assert.False(rig.Router.IsMenuBarActive);
    }

    [Fact]
    public void MouseOpen_ClickOnTheOpenTitle_ClosesAndGivesFocusBack()
    {
        var rig = Wire();
        Click(rig, 1);

        Click(rig, 1);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.False(rig.Router.IsMenuBarActive);
    }

    [Fact]
    public void MouseOpen_Alt_ClosesAndGivesFocusBack()
    {
        var rig = Wire();
        Click(rig, 1);

        TapAlt(rig.Router);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.False(rig.Router.IsMenuBarActive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MouseOpen_OneEscape_LeavesMenuMode_AndGivesFocusBackWithTheRing(bool hopFirst)
    {
        var rig = Wire();
        Click(rig, 1);
        if (hopFirst)
        {
            rig.Menu.OnKeyDown(VirtualKeys.Right);
            rig.Router.PushOverlay(rig.Menu.OpenPopupForTest!);
        }

        rig.Router.HandleKeyDown(VirtualKeys.Escape);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.False(rig.Router.IsMenuBarActive);
        Assert.False(rig.Menu.IsFocusVisible);
        Assert.Equal(-1, rig.Menu.KeyboardIndexForTest);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.True(rig.Field.IsFocusVisible);
    }

    [Fact]
    public void MouseOpen_EscapeWithASubmenuOpen_ClosesOnlyTheSubmenu()
    {
        var rig = Wire();
        Click(rig, 1);
        var popup = rig.Menu.OpenPopupForTest!;
        popup.AttachSubmenuForTest(new MenuPopup([], onDismiss: () => { }));

        rig.Router.HandleKeyDown(VirtualKeys.Escape);

        Assert.True(rig.Menu.IsDropdownOpenForTest);
        Assert.Null(popup.SubPopupForTest);
        Assert.True(rig.Router.IsMenuBarActiveByClick);

        rig.Router.HandleKeyDown(VirtualKeys.Escape);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.False(rig.Router.IsMenuBarActive);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
    }

    [Fact]
    public void MouseOpen_WithNothingFocused_OneEscape_LeavesNothingFocused()
    {
        var rig = Wire();
        rig.Router.SetFocus(null);
        Click(rig, 1);

        rig.Router.HandleKeyDown(VirtualKeys.Escape);

        Assert.Null(rig.Router.FocusedControl);
        Assert.Equal(-1, rig.Menu.KeyboardIndexForTest);
        Assert.False(rig.Menu.IsFocusVisible);
    }

    [Theory]
    [InlineData("tab")]
    [InlineData("alt")]
    public void ClickOnAFocusedBar_KeepsTheTwoStepEscape(string howFocused)
    {
        var rig = Wire();
        if (howFocused == "tab")
            rig.Router.SetFocus(rig.Menu, focusVisible: true);
        else
            TapAlt(rig.Router);
        Click(rig, 1);

        rig.Router.HandleKeyDown(VirtualKeys.Escape);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.Equal(1, rig.Menu.KeyboardIndexForTest);
        if (howFocused == "tab")
        {
            Assert.False(rig.Router.IsMenuBarActive);
            Assert.Same(rig.Menu, rig.Router.FocusedControl);
            Assert.True(rig.Menu.IsFocusVisible);
        }
        else
            Assert.True(rig.Router.IsMenuBarActive);

        rig.Router.HandleKeyDown(VirtualKeys.Escape);

        if (howFocused == "tab")
        {
            // A Tab-focused bar has no menu mode to leave, so it keeps its Tab ring (UX-6).
            Assert.Same(rig.Menu, rig.Router.FocusedControl);
            Assert.True(rig.Menu.IsFocusVisible);
        }
        else
        {
            Assert.False(rig.Router.IsMenuBarActive);
            Assert.Equal(-1, rig.Menu.KeyboardIndexForTest);
            Assert.Same(rig.Field, rig.Router.FocusedControl);
        }
    }

    [Theory]
    [InlineData("escape")]
    [InlineData("command")]
    [InlineData("outside click")]
    [InlineData("alt")]
    public void AfterMenuModeEnds_NoTitlePaintsABox(string ending)
    {
        var rig = Wire();
        Click(rig, 1);

        switch (ending)
        {
            case "escape":
                rig.Router.HandleKeyDown(VirtualKeys.Escape);
                break;
            case "command":
                rig.Menu.OpenPopupForTest!.ActivateIndexForTest(0);
                break;
            case "outside click":
                rig.Menu.OpenPopupForTest!.DismissForTest();
                break;
            default:
                TapAlt(rig.Router);
                break;
        }

        var recording = new RecordingDrawingContext();
        rig.Menu.RenderForHostTest(recording, 400, 32);
        Assert.Empty(FocusRingSweepTests.FocusMarks(recording));
    }

    [Fact]
    public void ClickOnACommandTitle_RunsIt_AndLeavesFocusOnTheField()
    {
        var rig = Wire();

        Click(rig, 3);

        Assert.Same(rig.Field, rig.FocusedWhenRun);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.False(rig.Router.IsMenuBarActive);
    }

    [Fact]
    public void AltCommand_StillGivesFocusBackWithTheRing()
    {
        var rig = Wire();
        TapAlt(rig.Router);
        rig.Menu.OnKeyDown(VirtualKeys.Down);

        rig.Menu.OpenPopupForTest!.ActivateIndexForTest(0);

        Assert.Same(rig.Field, rig.FocusedWhenRun);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.True(rig.Field.IsFocusVisible);
        Assert.False(rig.Router.IsMenuBarActive);
    }
}
