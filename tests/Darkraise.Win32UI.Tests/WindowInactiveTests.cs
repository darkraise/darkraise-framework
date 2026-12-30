namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A window over another program's (a recorder's bar) that must leave that program active: shown
/// <see cref="WindowShowMode.Inactive"/>, and styled <c>WS_EX_NOACTIVATE</c> so that Windows does not activate it on a
/// click. The framework must not activate it either: SetFocus, which a press on a button leads to, activates a window.
/// </summary>
[Collection("ThemeManager")]
public class WindowInactiveTests
{
    public WindowInactiveTests() => ThemeManager.Initialize();

    internal sealed class Bar : Window
    {
        public Bar() => ShowMode = WindowShowMode.Inactive;

        protected override uint GetWindowExStyle() => NativeConstants.WS_EX_NOACTIVATE;
    }

    /// <summary>Gives the window one button and presses it; the clicks it raised.</summary>
    private static int PressItsButton(Window window)
    {
        int clicks = 0;
        var button = new Button { Text = "Pause" };
        button.Click += () => clicks++;
        window.Add(button);
        window.SimulateHandleCreatedForTest();
        window.AttachInputForHostTest();
        window.ArrangeForHostTest(300, 100);
        window.InputRouter!.HandleMouseDown(MouseButton.Left, 20, 20);
        window.InputRouter.HandleMouseUp(MouseButton.Left, 20, 20);
        Assert.Same(button, window.FocusedControl);
        return clicks;
    }

    /// <summary>Puts one control in the window, filling it.</summary>
    internal static void Host(Window window, Control control)
    {
        window.Add(control);
        window.SimulateHandleCreatedForTest();
        window.AttachInputForHostTest();
        window.ArrangeForHostTest(300, 100);
    }

    /// <summary>Presses the control and lets go outside the window, so that nothing is clicked and no list opens.</summary>
    internal static void Press(Window window, int x = 20, int y = 20)
    {
        window.InputRouter!.HandleMouseDown(MouseButton.Left, x, y);
        window.InputRouter.HandleMouseUp(MouseButton.Left, -1, -1);
    }

    /// <summary>A control that takes text as a terminal does, through <see cref="Control.OnTextInput"/>.</summary>
    private sealed class Terminal : Control
    {
        public Terminal() => Focusable = true;

        protected internal override bool CapturesNativeInput => true;
    }

    public static TheoryData<string> TextFields =>
        [
            nameof(TextBox),
            nameof(Textarea),
            nameof(NumberInput),
            nameof(InputOTP),
            nameof(HotkeyInput),
            nameof(DatePicker),
            nameof(TimePicker),
            nameof(ComboBox),
            nameof(CodeDisplay),
            nameof(Terminal),
        ];

    private static Control TextField(string name) =>
        name switch
        {
            nameof(TextBox) => new TextBox(),
            nameof(Textarea) => new Textarea(),
            nameof(NumberInput) => new NumberInput(),
            nameof(InputOTP) => new InputOTP(),
            nameof(HotkeyInput) => new HotkeyInput(),
            nameof(DatePicker) => new DatePicker(),
            nameof(TimePicker) => new TimePicker(),
            nameof(ComboBox) => new ComboBox(),
            nameof(CodeDisplay) => new CodeDisplay(),
            nameof(Terminal) => new Terminal(),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    internal static void Activate(Window window, int state) =>
        window.HandleMessageForTest(NativeConstants.WM_ACTIVATE, state, IntPtr.Zero);

    [Fact]
    public void AWindowShownInactive_IsNotActive_UntilItIsActivated()
    {
        var window = new Window { TitleBar = new WindowTitleBar(), ShowMode = WindowShowMode.Inactive };

        window.SimulateHandleCreatedForTest();
        Assert.False(window.IsActive);
        Assert.False(window.TitleBar.WindowActive);

        Activate(window, NativeConstants.WA_CLICKACTIVE);
        Assert.True(window.IsActive);
        Assert.True(window.TitleBar.WindowActive);
    }

    [Fact]
    public void ATitleBarThatComesOrGoesLater_RefreshesTheFrameWithoutActivating()
    {
        var window = new Window { ShowMode = WindowShowMode.Inactive };
        window.SimulateHandleCreatedForTest();
        Assert.Null(window.FrameRefreshFlagsForTest);

        window.TitleBar = new WindowTitleBar();
        uint? given = window.FrameRefreshFlagsForTest;
        window.TitleBar = null;

        Assert.All(
            [given, window.FrameRefreshFlagsForTest],
            flags =>
            {
                Assert.NotNull(flags);
                Assert.NotEqual(0u, flags.Value & NativeConstants.SWP_FRAMECHANGED);
                Assert.NotEqual(0u, flags.Value & NativeConstants.SWP_NOACTIVATE);
            }
        );
    }

    [Theory]
    [InlineData(WindowShowMode.Activated)]
    [InlineData(WindowShowMode.Maximized)]
    [InlineData(WindowShowMode.Hidden)]
    public void AWindowShownAnyOtherWay_StartsActive(WindowShowMode mode)
    {
        var window = new Window { ShowMode = mode };

        window.SimulateHandleCreatedForTest();

        Assert.True(window.IsActive);
    }

    [Fact]
    public void APressOnAWindowThatMustNotActivate_ClicksWithoutTakingTheKeyboard()
    {
        var bar = new Bar();

        int clicks = PressItsButton(bar);

        Assert.Equal(1, clicks);
        Assert.Equal(0, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void OnceActivated_ThatWindowMovesTheKeyboardAsAnyOther_AndStopsWhenItIsLeft()
    {
        var bar = new Bar();
        PressItsButton(bar);

        Activate(bar, NativeConstants.WA_ACTIVE);
        bar.SetFocus(null);
        Assert.Equal(1, bar.NativeFocusGrabsForTest);

        Activate(bar, NativeConstants.WA_INACTIVE);
        bar.SetFocus(bar.Children[0]);
        Assert.Equal(1, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void AWindowOnlyShownInactive_TakesTheKeyboardWhenPressed()
    {
        var window = new Window { ShowMode = WindowShowMode.Inactive };

        PressItsButton(window);

        Assert.Equal(1, window.NativeFocusGrabsForTest);
    }

    [Theory]
    [MemberData(nameof(TextFields))]
    public void APressOnAFieldThatTakesText_TakesTheKeyboard(string field)
    {
        var bar = new Bar();
        Host(bar, TextField(field));

        Press(bar);

        Assert.NotNull(bar.FocusedControl);
        Assert.Equal(1, bar.NativeFocusGrabsForTest);
    }

    [Theory]
    [MemberData(nameof(TextFields))]
    public void APressOnThatFieldAgain_TakesTheKeyboardBack_OnceTheWindowWasLeft(string field)
    {
        var bar = new Bar();
        Host(bar, TextField(field));
        Press(bar);
        Control? focused = bar.FocusedControl;
        Activate(bar, NativeConstants.WA_ACTIVE);
        int grabs = bar.NativeFocusGrabsForTest;

        Press(bar);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);

        Activate(bar, NativeConstants.WA_INACTIVE);
        Press(bar);
        Assert.Same(focused, bar.FocusedControl);
        Assert.Equal(grabs + 1, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void APressOnAReadOnlyComboBox_LeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar();
        var box = new ComboBox { IsReadOnly = true };
        Host(bar, box);

        Press(bar);

        Assert.Same(box, bar.FocusedControl);
        Assert.Equal(0, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void ATextFieldOfAWebPage_TakesTheKeyboardEachTimeItIsPressed_AndTheRestOfThePageDoesNot()
    {
        using var web = new WebViewHarness();
        var bar = new Bar();
        Host(bar, web.View);
        web.Load("<input id=t><button id=b>b</button>");
        var field = web.Page.BoxOf("#t")!.Value;
        var button = web.Page.BoxOf("#b")!.Value;

        Press(bar, (int)(button.X + button.Width / 2), (int)(button.Y + button.Height / 2));
        Assert.Same(web.View, bar.FocusedControl);
        Assert.Equal(0, bar.NativeFocusGrabsForTest);

        (int x, int y) = ((int)(field.X + field.Width / 2), (int)(field.Y + field.Height / 2));
        Press(bar, x, y);
        Assert.IsType<TextBox>(bar.FocusedControl);
        Assert.Equal(1, bar.NativeFocusGrabsForTest);
        Press(bar, x, y);
        Assert.Equal(2, bar.NativeFocusGrabsForTest);

        // The field's border is the page's, not the editor's, but a press on it goes on in the open editor.
        Press(bar, (int)field.X, (int)field.Y);
        Assert.IsType<TextBox>(bar.FocusedControl);
        Assert.Equal(3, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void ASecondPressOnAButton_StillLeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar();
        Host(bar, new Button { Text = "Pause" });

        Press(bar);
        Press(bar);

        Assert.Equal(0, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void ATimeListThatClosesOnceTheWindowWasLeft_LeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar();
        var picker = new TimePicker { SimulatePopoverOpenForTest = true };
        Host(bar, picker);
        Press(bar, picker.TriggerForTest.X + 2);
        Assert.True(picker.IsOpen);
        Activate(bar, NativeConstants.WA_ACTIVE);
        int grabs = bar.NativeFocusGrabsForTest;

        // What Windows and then the popup arbiter do when the user goes to another program.
        Activate(bar, NativeConstants.WA_INACTIVE);
        picker.PopoverForTest!.DismissForEscapeForTest();

        Assert.False(picker.IsOpen);
        Assert.Same(picker.FieldForTest, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void FocusingTheFocusedFieldAgainFromCode_LeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar();
        var box = new TextBox();
        Host(bar, box);
        Press(bar);
        Activate(bar, NativeConstants.WA_ACTIVE);
        int grabs = bar.NativeFocusGrabsForTest;

        Activate(bar, NativeConstants.WA_INACTIVE);
        box.Focus();

        Assert.Same(box, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void ASecondPressOnAFieldInAPopover_TakesTheKeyboardBack_OnceTheWindowWasLeft()
    {
        var bar = new Bar();
        var opener = new Button { Text = "Name" };
        Host(bar, opener);
        var box = new TextBox();
        var popover = new Popover { Target = opener, Content = box };
        popover.OpenOnStackForTest();
        popover.PressAndFocusChildForTest(box, 1, 1);
        Assert.Same(box, bar.FocusedControl);
        Activate(bar, NativeConstants.WA_ACTIVE);
        int grabs = bar.NativeFocusGrabsForTest;

        Activate(bar, NativeConstants.WA_INACTIVE);
        popover.PressAndFocusChildForTest(box, 1, 1);

        Assert.Equal(grabs + 1, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void ATimeListClosedAfterAPressInIt_LeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar();
        var picker = new TimePicker { SimulatePopoverOpenForTest = true };
        Host(bar, picker);
        Press(bar, picker.TriggerForTest.X + 2);
        Activate(bar, NativeConstants.WA_ACTIVE);
        ListBox hours = picker.HourListForTest!;
        picker.PopoverForTest!.PressAndFocusChildForTest(hours, 1, 1);
        Assert.Same(hours, bar.FocusedControl);
        int grabs = bar.NativeFocusGrabsForTest;

        Activate(bar, NativeConstants.WA_INACTIVE);
        picker.PopoverForTest.DismissForEscapeForTest();

        Assert.Same(picker.FieldForTest, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void ACalendarClosedAfterAPressInIt_LeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar();
        var picker = new DatePicker { SimulatePopoverOpenForTest = true };
        Host(bar, picker);
        Press(bar, picker.TriggerForTest.X + 2);
        Assert.True(picker.IsOpen);
        Activate(bar, NativeConstants.WA_ACTIVE);
        Calendar calendar = picker.CalendarForTest!;
        picker.PopoverForTest!.PressAndFocusChildForTest(calendar, 1, 1);
        Assert.Same(calendar, bar.FocusedControl);
        int grabs = bar.NativeFocusGrabsForTest;

        Activate(bar, NativeConstants.WA_INACTIVE);
        picker.PopoverForTest.DismissForEscapeForTest();

        Assert.Same(picker.FieldForTest, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFieldOnThePageATabChangeBrings_TakesTheKeyboardOnlyWhileTheWindowIsActive(bool active)
    {
        var bar = new Bar();
        var button = new Button { Text = "Pause" };
        var first = new Panel();
        first.Add(button);
        var box = new TextBox();
        var second = new Panel();
        second.Add(box);
        var tabs = new TabControl { ContentAnimation = TabContentAnimation.None };
        tabs.AddTab(new TabItem("Run", first));
        tabs.AddTab(new TabItem("Name", second));
        Host(bar, tabs);
        bar.SetFocus(button);
        Assert.Equal(0, bar.NativeFocusGrabsForTest);
        if (active)
            Activate(bar, NativeConstants.WA_ACTIVE);

        tabs.ActiveTabIndex = 1;

        Assert.Same(box, bar.FocusedControl);
        Assert.Equal(active, bar.NativeFocusGrabsForTest > 0);
    }

    [Fact]
    public void AWebFieldsEditorThatClosesOnceTheWindowWasLeft_LeavesTheKeyboardWhereItIs()
    {
        using var web = new WebViewHarness();
        var bar = new Bar();
        Host(bar, web.View);
        web.Load("<input id=t><script>setTimeout(() => document.querySelector('#t').remove(), 100)</script>");
        Assert.True(web.View.FocusElement("#t"));
        web.Settle();
        Assert.IsType<TextBox>(bar.FocusedControl);
        int grabs = bar.NativeFocusGrabsForTest;

        web.Run(TimeSpan.FromMilliseconds(200)); // a page's script runs in a window that is not active

        Assert.Same(web.View, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void ACalendarThatClosesOnceTheWindowWasLeft_LeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar();
        var picker = new DatePicker { SimulatePopoverOpenForTest = true };
        Host(bar, picker);
        Press(bar);
        Activate(bar, NativeConstants.WA_ACTIVE);
        picker.OnKeyDown(0x73); // VK_F4 opens the calendar and moves the focus into its grid
        Assert.Same(picker.GridFocusProxyForTest, bar.FocusedControl);
        int grabs = bar.NativeFocusGrabsForTest;

        Activate(bar, NativeConstants.WA_INACTIVE);
        picker.PopoverForTest!.DismissForEscapeForTest();

        Assert.Same(picker.FieldForTest, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void AMenuCommandPressedBesideTheFocusedField_LeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar { Layout = new StackLayout(Orientation.Vertical) };
        var menu = new Menu { Height = 30 };
        menu.Items.Add(new MenuItem { Text = "Refresh" });
        bar.Add(menu);
        var box = new TextBox { Height = 30 };
        Host(bar, box);
        Press(bar, box.X + 20, box.Y + 10);
        Assert.Same(box, bar.FocusedControl);
        int grabs = bar.NativeFocusGrabsForTest;

        Press(bar, menu.X + 20, menu.Y + 10);

        Assert.Same(box, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }

    [Fact]
    public void MenuModeThatEndsOnceTheWindowWasLeft_LeavesTheKeyboardWhereItIs()
    {
        var bar = new Bar { Layout = new StackLayout(Orientation.Vertical) };
        bar.Add(new Menu { Height = 30 });
        var box = new TextBox { Height = 30 };
        Host(bar, box);
        Press(bar, box.X + 20, box.Y + 10);
        Activate(bar, NativeConstants.WA_ACTIVE);
        bar.InputRouter!.HandleSystemKeyDown(0x79, isRepeat: false, ctrlHeld: false); // F10 enters menu mode
        Assert.True(bar.InputRouter.IsMenuBarActive);
        int grabs = bar.NativeFocusGrabsForTest;

        Activate(bar, NativeConstants.WA_INACTIVE);
        bar.InputRouter.ExitMenuBar();

        Assert.Same(box, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void ANativeFieldThatGetsItsFocusBack_TakesTheKeyboardOnlyWhileTheWindowIsActive(bool active, int grabs)
    {
        var bar = new Bar();
        var box = new TextBox();
        Host(bar, box);
        bar.SetFocus(box);
        var popover = new Popover();
        var inside = new Button();
        popover.Add(inside);
        Activate(bar, NativeConstants.WA_ACTIVE);
        bar.InputRouter!.PushFocusScope(popover, inside);
        Activate(bar, active ? NativeConstants.WA_ACTIVE : NativeConstants.WA_INACTIVE);

        // Not a window: Windows refuses it the focus, so the test takes the keyboard from nobody.
        box.AttachEditForTest(1);
        bar.InputRouter.PopFocusScope(popover);
        box.AttachEditForTest(IntPtr.Zero);

        Assert.Same(box, bar.FocusedControl);
        Assert.Equal(grabs, box.NativeFocusGrabsForTest);
    }
}
