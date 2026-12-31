using Darkraise.Dialogs;
using Darkraise.Git.Graph;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// Acceptance tests for the EP-05 spec (input-first dialog focus, a ring on every Tab stop, one-Esc click menus).
/// Each test name starts with a&lt;n&gt;, the statement it checks.
/// </summary>
[Collection("ThemeManager")]
public class Ep05FocusDialogsAcceptanceTests
{
    public Ep05FocusDialogsAcceptanceTests() => ThemeManager.Initialize();

    // ── Dialog helpers ──

    private static Panel Body(params Control[] controls)
    {
        var body = new Panel { Layout = new StackLayout(Orientation.Vertical) };
        foreach (var control in controls)
            body.Add(control);
        return body;
    }

    private static WindowDialog Open(Control body, DialogButtons? buttons = DialogButtons.OKCancel, bool modal = true)
    {
        var dialog = new WindowDialog
        {
            Buttons = buttons,
            Content = body,
            IsModal = modal,
        };
        dialog.OpenForHostTest();
        return dialog;
    }

    private static TextBox Field(bool multiline, string text = "") =>
        multiline ? new Textarea { Text = text } : new TextBox { Text = text };

    private static string? FocusedButtonText(WindowDialog dialog) => (dialog.FocusedControl as Button)?.Text;

    // ── A1 ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void a1_first_writable_text_field_in_tab_order_takes_focus_with_ring(bool multiline)
    {
        var first = Field(multiline);
        var second = Field(multiline);
        var dialog = Open(Body(new Label { Text = "Name" }, new CheckBox { Text = "Track" }, first, second));

        Assert.Same(first, dialog.FocusedControl);
        Assert.True(first.IsFocusVisible);
    }

    [Fact]
    public void a1_tab_order_is_document_order_through_nested_panels()
    {
        var early = new TextBox();
        var late = new TextBox();
        var dialog = Open(Body(Body(new CheckBox { Text = "x" }), Body(Body(early)), Body(late)));

        Assert.Same(early, dialog.FocusedControl);
    }

    [Fact]
    public void a1_a_multiline_field_before_a_single_line_one_wins_by_order_alone()
    {
        var area = new Textarea();
        var box = new TextBox();
        var dialog = Open(Body(area, box));

        Assert.Same(area, dialog.FocusedControl);
        Assert.True(area.IsFocusVisible);
    }

    // ── A2 ──

    [Theory]
    [InlineData(DialogButtons.OKCancel, "Cancel")]
    [InlineData(DialogButtons.YesNoCancel, "Cancel")]
    [InlineData(DialogButtons.OK, "OK")]
    [InlineData(DialogButtons.YesNo, "Yes")]
    public void a2_no_text_field_opens_on_cancel_else_the_default_button(DialogButtons buttons, string expected)
    {
        var dialog = Open(Body(new Label { Text = "Sure?" }), buttons);

        Assert.Equal(expected, FocusedButtonText(dialog));
        Assert.True(dialog.FocusedControl!.IsFocusVisible);
    }

    [Theory]
    [InlineData(true, "Discard")]
    [InlineData(false, "Save")]
    public void a2_custom_footer_without_a_text_field_opens_on_its_cancel_else_its_default(bool hasCancel, string expected)
    {
        var save = new Button { Text = "Save" };
        var discard = new Button { Text = "Discard" };
        var row = new Panel();
        row.Add(discard);
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = hasCancel ? discard : null,
            Content = Body(new Label { Text = "Nothing to type" }),
        };

        dialog.OpenForHostTest();

        Assert.Equal(expected, FocusedButtonText(dialog));
    }

    // ── A3 ──

    [Theory]
    [InlineData("read-only")]
    [InlineData("disabled")]
    [InlineData("hidden")]
    public void a3_an_unusable_text_field_never_takes_focus_and_a_later_writable_one_does(string kind)
    {
        TextBox Unusable() =>
            kind switch
            {
                "read-only" => new TextBox { IsReadOnly = true },
                "disabled" => new TextBox { Enabled = false },
                _ => new TextBox { Visible = false },
            };

        var alone = Unusable();
        var dialogAlone = Open(Body(alone));
        Assert.NotSame(alone, dialogAlone.FocusedControl);
        Assert.Equal("Cancel", FocusedButtonText(dialogAlone));

        var skipped = Unusable();
        var writable = new TextBox();
        var dialog = Open(Body(skipped, writable));
        Assert.Same(writable, dialog.FocusedControl);
    }

    [Theory]
    [InlineData("checkbox")]
    [InlineData("combo")]
    [InlineData("radio")]
    [InlineData("list")]
    public void a3_a_choice_control_never_takes_focus(string kind)
    {
        Control choice;
        switch (kind)
        {
            case "checkbox":
                choice = new CheckBox { Text = "Check" };
                break;
            case "combo":
                var combo = new ComboBox();
                combo.Items.AddRange(["one", "two"]);
                choice = combo;
                break;
            case "radio":
                choice = new RadioGroup().AddOption("One", "1").AddOption("Two", "2");
                break;
            default:
                var list = new ListBox();
                list.Items.AddRange(["one", "two"]);
                choice = list;
                break;
        }

        var dialog = Open(Body(choice));

        Assert.Equal("Cancel", FocusedButtonText(dialog));
        Assert.NotSame(choice, dialog.FocusedControl);
    }

    [Fact]
    public void a3_a_choice_control_ahead_of_a_text_field_does_not_take_focus_from_it()
    {
        var combo = new ComboBox();
        combo.Items.AddRange(["one", "two"]);
        var field = new TextBox();
        var dialog = Open(Body(new CheckBox { Text = "Check" }, combo, field));

        Assert.Same(field, dialog.FocusedControl);
    }

    // ── A4 ──

    private static (WindowDialog Dialog, Button Ok, TextBox Field) NominatedDialog(Action<Button> tweak)
    {
        var ok = new Button { Text = "OK" };
        tweak(ok);
        var cancel = new Button { Text = "Cancel" };
        var row = new Panel();
        row.Add(ok);
        row.Add(cancel);
        var field = new TextBox();
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = ok,
            CancelButton = cancel,
            InitialFocusButton = ok,
            Content = Body(field),
        };
        dialog.OpenForHostTest();
        return (dialog, ok, field);
    }

    [Fact]
    public void a4_an_enabled_visible_initial_focus_button_wins_over_the_text_field()
    {
        var (dialog, ok, _) = NominatedDialog(_ => { });

        Assert.Same(ok, dialog.FocusedControl);
        Assert.True(ok.IsFocusVisible);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("hidden")]
    public void a4_a_disabled_or_hidden_initial_focus_button_is_skipped(string kind)
    {
        var (dialog, ok, field) = NominatedDialog(b =>
        {
            if (kind == "disabled")
                b.Enabled = false;
            else
                b.Visible = false;
        });

        Assert.NotSame(ok, dialog.FocusedControl);
        Assert.Same(field, dialog.FocusedControl);
    }

    [Fact]
    public void a4_a_focus_call_made_after_opening_replaces_both_rules()
    {
        // The real onShown callback runs after Show(), which needs an HWND and has no host-test seam; this pins the
        // observable half: a consumer's own focus call after the opening focus is not undone.
        var (dialog, ok, field) = NominatedDialog(_ => { });
        Assert.Same(ok, dialog.FocusedControl);

        var cancel = (Button)dialog.CancelButton!;
        dialog.SetFocus(cancel, focusVisible: true);

        Assert.Same(cancel, dialog.FocusedControl);
        Assert.NotSame(field, dialog.FocusedControl);
    }

    // ── A5 ──

    [Fact]
    public void a5_enter_in_a_single_line_initial_field_closes_with_the_default_result()
    {
        var dialog = Open(Body(new TextBox()));
        DialogResult? result = null;
        dialog.Closed += r => result = r;

        var handled = Assert.IsType<TextBox>(dialog.FocusedControl).HandleEnterKeyDown(shift: false, ctrl: false);

        Assert.True(handled);
        Assert.Equal(DialogResult.OK, result);
    }

    [Fact]
    public void a5_enter_in_a_single_line_initial_field_runs_the_default_buttons_command()
    {
        int runs = 0;
        var save = new Button { Text = "Save", Command = new RelayCommand(() => runs++) };
        var cancel = new Button { Text = "Cancel" };
        var row = new Panel();
        row.Add(cancel);
        row.Add(save);
        var field = new TextBox();
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = cancel,
            Content = Body(field),
        };
        dialog.OpenForHostTest();
        Assert.Same(field, dialog.FocusedControl);

        Assert.True(field.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(1, runs);
    }

    // ── A6 ──

    [Fact]
    public void a6_enter_in_a_multiline_initial_field_inserts_a_line_break_and_ctrl_enter_runs_the_default()
    {
        var dialog = Open(Body(new Textarea()));
        DialogResult? result = null;
        dialog.Closed += r => result = r;
        var area = Assert.IsType<Textarea>(dialog.FocusedControl);

        Assert.False(area.HandleEnterKeyDown(shift: false, ctrl: false));
        Assert.Null(result);

        Assert.True(area.HandleEnterKeyDown(shift: false, ctrl: true));
        Assert.Equal(DialogResult.OK, result);
    }

    [Fact]
    public void a6_enter_in_a_multiline_initial_field_does_not_click_the_default_button()
    {
        int runs = 0;
        var save = new Button { Text = "Save", Command = new RelayCommand(() => runs++) };
        var row = new Panel();
        row.Add(save);
        var area = new Textarea();
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            Content = Body(area),
        };
        dialog.OpenForHostTest();

        Assert.False(area.HandleEnterKeyDown(shift: false, ctrl: false));
        Assert.Equal(0, runs);
        Assert.True(area.HandleEnterKeyDown(shift: false, ctrl: true));
        Assert.Equal(1, runs);
    }

    // ── A7, A8 ──

    [Fact]
    public void a7_a_single_line_initial_field_opens_with_all_text_selected_and_refocus_does_not_reselect()
    {
        var box = new TextBox { Text = "feature/login" };
        var dialog = Open(Body(box, new TextBox { Text = "other" }));
        Assert.Same(box, dialog.FocusedControl);
        Assert.Equal((0, 13), box.PendingSelectionForTest);

        box.Select(2, 3);
        Assert.Equal((2, 5), box.PendingSelectionForTest);

        var moved = dialog.MoveFocusForHostTest();
        Assert.NotSame(box, moved!.Value.Control);
        dialog.SetFocus(box, focusVisible: true);

        Assert.Same(box, dialog.FocusedControl);
        Assert.Equal((2, 5), box.PendingSelectionForTest);
    }

    [Fact]
    public void a7_an_empty_single_line_initial_field_opens_focused()
    {
        var box = new TextBox();
        var dialog = Open(Body(box));

        Assert.Same(box, dialog.FocusedControl);
    }

    [Fact]
    public void a8_a_multiline_initial_field_opens_with_the_caret_at_the_start_and_nothing_selected()
    {
        var area = new Textarea { Text = "first line\nsecond line\nthird" };
        var dialog = Open(Body(area));

        Assert.Same(area, dialog.FocusedControl);
        Assert.Equal((0, 0), area.PendingSelectionForTest);
    }

    // ── A12 ──

    [Fact]
    public void a12_attach_input_lets_a_never_shown_window_take_focus_without_a_handle()
    {
        var field = new TextBox();
        var window = new Window { Width = 400, Height = 300 };
        window.Add(field);

        window.SetFocus(field);
        Assert.Null(window.FocusedControl);

        window.AttachInputForHostTest();
        window.AttachInputForHostTest();
        window.SetFocus(field, focusVisible: true);

        Assert.Same(field, window.FocusedControl);
        Assert.True(field.IsFocusVisible);
        Assert.Equal(IntPtr.Zero, window.Handle);
    }

    [Fact]
    public void a12_open_for_host_test_places_the_initial_focus_without_a_handle()
    {
        var field = new TextBox();
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Content = Body(field) };

        dialog.OpenForHostTest();

        Assert.Same(field, dialog.FocusedControl);
        Assert.True(field.IsFocusVisible);
        Assert.Equal(IntPtr.Zero, dialog.Handle);
    }

    [Fact]
    public void a12_move_focus_walks_tab_and_shift_tab_order_with_the_ring()
    {
        var a = new Button { Text = "A" };
        var b = new Button { Text = "B" };
        var c = new Button { Text = "C" };
        var window = new Window { Width = 400, Height = 300 };
        window.Add(a);
        window.Add(new Label { Text = "not a stop" });
        window.Add(b);
        window.Add(c);
        window.AttachInputForHostTest();

        var forward = new List<Control>();
        for (int i = 0; i < 4; i++)
            forward.Add(window.MoveFocusForHostTest()!.Value.Control);
        Assert.Equal([a, b, c, a], forward);
        Assert.True(a.IsFocusVisible);

        var backward = new List<Control>();
        for (int i = 0; i < 3; i++)
            backward.Add(window.MoveFocusForHostTest(reverse: true)!.Value.Control);
        Assert.Equal([c, b, a], backward);
        Assert.Same(a, window.FocusedControl);
        Assert.True(a.IsFocusVisible);
        Assert.False(b.IsFocusVisible);
    }

    [Fact]
    public void a12_move_focus_reports_a_stop_that_keeps_tab()
    {
        var button = new Button { Text = "Plain" };
        var editor = new CodeDisplay { ReadOnly = false };
        var window = new Window { Width = 400, Height = 300 };
        window.Add(button);
        window.Add(editor);
        window.AttachInputForHostTest();

        var plain = window.MoveFocusForHostTest()!.Value;
        var keeping = window.MoveFocusForHostTest()!.Value;

        Assert.Same(button, plain.Control);
        Assert.False(plain.KeepsTab);
        Assert.Same(editor, keeping.Control);
        Assert.True(keeping.KeepsTab);
    }

    [Fact]
    public void a12_move_focus_on_a_window_with_no_focusable_control_returns_null_and_changes_nothing()
    {
        var window = new Window { Width = 400, Height = 300 };
        window.Add(new Label { Text = "just text" });
        window.Add(new Divider());
        window.AttachInputForHostTest();

        Assert.Null(window.MoveFocusForHostTest());
        Assert.Null(window.MoveFocusForHostTest(reverse: true));
        Assert.Null(window.FocusedControl);
    }

    [Fact]
    public void a12_move_focus_requires_attached_input()
    {
        var window = new Window { Width = 400, Height = 300 };
        window.Add(new Button());

        Assert.Throws<InvalidOperationException>(() => window.MoveFocusForHostTest());
    }

    // ── Menu rig ──

    private const int Alt = 0x12;

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private sealed record Rig(Window Window, Menu Menu, FocusProbe Field, InputRouter Router);

    private static Rig Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var menu = new Menu { Width = 400, Height = 32 };
        foreach (var title in new[] { "File", "Edit", "View" })
        {
            var top = new MenuItem { Text = title };
            top.Children.Add(new MenuItem { Text = "Item", Command = new RelayCommand(() => { }) });
            menu.Items.Add(top);
        }
        var field = new FocusProbe { Width = 100, Height = 30 };
        foreach (var control in new Control[] { menu, field })
        {
            window.Add(control);
            control.OwnerWindow = window;
            control.IsVisualNode = true;
        }
        menu.ArrangeOverride(new Rectangle(0, 0, 400, 32));
        field.ArrangeOverride(new Rectangle(0, 100, 100, 30));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(field, focusVisible: true);
        return new Rig(window, menu, field, router);
    }

    private static void ClickTitle(Rig rig, int index)
    {
        int x = 0;
        for (int i = 0; i < index; i++)
            x += rig.Menu.GetItemWidthForTest(rig.Menu.Items[i].Text);
        x += rig.Menu.GetItemWidthForTest(rig.Menu.Items[index].Text) / 2;
        var before = rig.Menu.OpenPopupForTest;
        rig.Router.HandleMouseDown(MouseButton.Left, x, 16);
        rig.Router.HandleMouseUp(MouseButton.Left, x, 16);
        // A popup registers with the router when its HWND shows, which a hostless menu never creates.
        if (rig.Menu.OpenPopupForTest is { } popup && !ReferenceEquals(popup, before))
            rig.Router.PushOverlay(popup);
    }

    private static void TapAlt(InputRouter router)
    {
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);
        router.HandleSystemKeyUp(Alt);
    }

    private static void PressF10(InputRouter router) =>
        router.HandleSystemKeyDown(VirtualKeys.F10, isRepeat: false, ctrlHeld: false);

    private static void Esc(Rig rig) => rig.Router.HandleKeyDown(VirtualKeys.Escape);

    /// <summary>Hops the bar to title <paramref name="index"/> by arrows and opens its dropdown with Down.</summary>
    private static void OpenByKeys(Rig rig, int index)
    {
        for (int i = 0; i < index; i++)
            rig.Router.HandleKeyDown(VirtualKeys.Right);
        var before = rig.Menu.OpenPopupForTest;
        rig.Router.HandleKeyDown(VirtualKeys.Down);
        if (rig.Menu.OpenPopupForTest is { } popup && !ReferenceEquals(popup, before))
            rig.Router.PushOverlay(popup);
    }

    private static int FocusBoxCount(Rig rig)
    {
        var tokens = ThemeManager.Current;
        var ring = FocusRing.Default(tokens);
        var colours = new HashSet<Color> { tokens.BorderFocus, ring.Color };
        if (ring.InnerColor is { } inner)
            colours.Add(inner);
        var recording = new RecordingDrawingContext();
        rig.Menu.RenderForHostTest(recording, 400, 32);
        return recording.Rects.Count(rect => colours.Contains(rect.Color) || colours.Contains(rect.BorderColor));
    }

    // ── A15 ──

    [Fact]
    public void a15_click_opened_menu_leaves_menu_mode_in_one_escape_and_focus_returns()
    {
        var rig = Wire();
        Assert.False(rig.Menu.IsFocusVisible);
        ClickTitle(rig, 1);
        Assert.True(rig.Menu.IsDropdownOpenForTest);

        Esc(rig);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.False(rig.Router.IsMenuBarActive);
        Assert.False(rig.Menu.IsFocusVisible);
        Assert.Equal(-1, rig.Menu.KeyboardIndexForTest);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
        Assert.True(rig.Field.IsFocusVisible);
    }

    [Fact]
    public void a15_one_escape_after_a_neighbour_hop_also_leaves_menu_mode()
    {
        var rig = Wire();
        ClickTitle(rig, 0);
        rig.Router.HandleKeyDown(VirtualKeys.Right);
        if (rig.Menu.OpenPopupForTest is { } hopped)
            rig.Router.PushOverlay(hopped);
        Assert.True(rig.Menu.IsDropdownOpenForTest);

        Esc(rig);

        Assert.False(rig.Router.IsMenuBarActive);
        Assert.False(rig.Menu.IsFocusVisible);
        Assert.Same(rig.Field, rig.Router.FocusedControl);
    }

    // ── A16 ──

    [Theory]
    [InlineData("alt")]
    [InlineData("f10")]
    public void a16_a_keyboard_entered_menu_keeps_the_two_step_escape(string entry)
    {
        var rig = Wire();
        if (entry == "alt")
            TapAlt(rig.Router);
        else
            PressF10(rig.Router);
        Assert.True(rig.Router.IsMenuBarActive);
        Assert.True(FocusBoxCount(rig) > 0, "the box shows on the first title once the bar is entered");
        OpenByKeys(rig, 1);
        Assert.True(rig.Menu.IsDropdownOpenForTest);
        Assert.Equal(1, rig.Menu.OpenIndexForTest);

        Esc(rig);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.True(rig.Router.IsMenuBarActive);
        Assert.Equal(1, rig.Menu.KeyboardIndexForTest);
        Assert.True(FocusBoxCount(rig) > 0, "the box stays on the title that was open");

        Esc(rig);

        Assert.False(rig.Router.IsMenuBarActive);
        Assert.Equal(-1, rig.Menu.KeyboardIndexForTest);
        Assert.Equal(0, FocusBoxCount(rig));
        Assert.Same(rig.Field, rig.Router.FocusedControl);
    }

    [Fact]
    public void a16_a_click_on_a_tab_focused_bar_closes_on_the_first_escape_with_the_box_and_keeps_its_ring_after_the_second()
    {
        var rig = Wire();
        rig.Router.SetFocus(rig.Menu, focusVisible: true);
        ClickTitle(rig, 1);
        Assert.True(rig.Menu.IsDropdownOpenForTest);

        Esc(rig);

        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.False(rig.Router.IsMenuBarActive);
        Assert.Equal(1, rig.Menu.KeyboardIndexForTest);
        Assert.Same(rig.Menu, rig.Router.FocusedControl);
        Assert.True(FocusBoxCount(rig) > 0, "the box is on the title that was open");

        Esc(rig);

        Assert.False(rig.Router.IsMenuBarActive);
        Assert.Same(rig.Menu, rig.Router.FocusedControl);
        Assert.True(rig.Menu.IsFocusVisible);
    }

    // ── A17 ──

    [Theory]
    [InlineData("click", "escape")]
    [InlineData("click", "command")]
    [InlineData("click", "outside click")]
    [InlineData("click", "alt")]
    [InlineData("alt", "escape")]
    [InlineData("alt", "command")]
    [InlineData("alt", "outside click")]
    [InlineData("alt", "alt")]
    [InlineData("f10", "escape")]
    [InlineData("f10", "alt")]
    public void a17_after_menu_mode_ends_no_title_paints_a_box(string entry, string ending)
    {
        var rig = Wire();
        switch (entry)
        {
            case "click":
                ClickTitle(rig, 1);
                break;
            case "alt":
                TapAlt(rig.Router);
                Assert.True(FocusBoxCount(rig) > 0, "positive control: the entered bar paints a box");
                OpenByKeys(rig, 1);
                break;
            default:
                PressF10(rig.Router);
                OpenByKeys(rig, 1);
                break;
        }
        Assert.True(rig.Menu.IsDropdownOpenForTest);

        switch (ending)
        {
            case "escape":
                Esc(rig);
                if (rig.Router.IsMenuBarActive)
                    Esc(rig);
                break;
            case "command":
                rig.Menu.OpenPopupForTest!.ActivateIndexForTest(0);
                break;
            case "outside click":
                rig.Menu.OpenPopupForTest!.DismissForTest();
                break;
            default:
                if (entry == "f10")
                    PressF10(rig.Router);
                else
                    TapAlt(rig.Router);
                break;
        }

        Assert.False(rig.Router.IsMenuBarActive);
        Assert.False(rig.Menu.IsDropdownOpenForTest);
        Assert.False(rig.Menu.IsFocusVisible);
        Assert.Equal(0, FocusBoxCount(rig));
    }

    [Fact]
    public void a17_a_click_opened_menu_with_nothing_focused_before_leaves_nothing_focused_after_one_escape()
    {
        var rig = Wire();
        rig.Router.SetFocus(null);
        Assert.Null(rig.Router.FocusedControl);
        ClickTitle(rig, 1);
        Assert.True(rig.Menu.IsDropdownOpenForTest);

        Esc(rig);

        Assert.Null(rig.Router.FocusedControl);
        Assert.False(rig.Router.IsMenuBarActive);
        Assert.False(rig.Menu.IsFocusVisible);
        Assert.Equal(0, FocusBoxCount(rig));
    }
}

/// <summary>
/// A11: every public control type is built (empty and populated where it holds items), hosted in a never-shown
/// window, and each Tab stop it exposes must paint a focus-colour stroke inside its active clip while focus-visible
/// that it does not paint when focused without the ring.
/// </summary>
[Collection("ThemeManager")]
public class Ep05FocusDialogsSweepAcceptanceTests
{
    public Ep05FocusDialogsSweepAcceptanceTests() => ThemeManager.Initialize();

    private const int W = 480;
    private const int H = 320;

    private static IEnumerable<Type> PublicControlTypes() =>
        typeof(Control)
            .Assembly.GetTypes()
            .Where(t => t.IsPublic && !t.IsAbstract && typeof(Control).IsAssignableFrom(t) && !typeof(Window).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal);

    private static IEnumerable<(string Case, Func<Control> Build)> CasesOf(Type type)
    {
        if (
            !SweepContent.DefaultIsNotSwept.Contains(type)
            && type.GetConstructor(
                System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic,
                Type.EmptyTypes
            )
                is not null
        )
            yield return ("default", () => (Control)Activator.CreateInstance(type, nonPublic: true)!);
        if (SweepContent.Variants.TryGetValue(type, out var variants))
            foreach (var variant in variants)
                yield return variant;
    }

    private const int Inset = 16;

    private static (Window Window, int Height) Host(Control control)
    {
        var body = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical),
            Padding = new Padding(Inset, Inset, Inset, Inset),
        };
        body.Add(control);
        var window = new Window { Width = W, Height = H };
        window.Add(body);
        window.AttachInputForHostTest();
        try
        {
            body.LayOutForHostTest(W, H);
        }
        catch (Exception)
        {
            control.Height = 120;
            body.LayOutForHostTest(W, H);
        }
        if (control.Height <= 0 || control.Width <= 0)
        {
            if (control.Height <= 0)
                control.Height = 120;
            if (control.Width <= 0)
                control.Width = 120;
            body.LayOutForHostTest(W, H);
        }
        int height = Math.Max(H, control.Y + control.Height + Inset);
        if (height > H)
            body.LayOutForHostTest(W, height);
        return (window, height);
    }

    private static List<Control> StopsOf(Window window)
    {
        var stops = new List<Control>();
        while (stops.Count < 64 && window.MoveFocusForHostTest() is { } stop && !stops.Contains(stop.Control))
            stops.Add(stop.Control);
        return stops;
    }

    private static HashSet<Color> FocusColours(Control stop)
    {
        var tokens = ThemeManager.Current;
        var ring = FocusRing.Default(tokens);
        var colours = new HashSet<Color> { tokens.BorderFocus, tokens.Primary.Base, ring.Color };
        if (ring.InnerColor is { } inner)
            colours.Add(inner);
        if (stop.CurrentBoxStyle.FocusRing is { } own)
        {
            colours.Add(own.Color);
            if (own.InnerColor is { } ownInner)
                colours.Add(ownInner);
        }
        return colours;
    }

    private static bool IsStroke(RecordingDrawingContext.RecordedRect rect, HashSet<Color> colours) =>
        rect.Op.StartsWith("Draw", StringComparison.Ordinal) || rect.Op.StartsWith("Stroke", StringComparison.Ordinal)
            ? colours.Contains(rect.Color)
            : rect.Op == "FillRoundedRectWithBorder" && colours.Contains(rect.BorderColor);

    private static List<RecordingDrawingContext.RecordedRect> Strokes(Window window, int height, HashSet<Color> colours)
    {
        var recording = new RecordingDrawingContext();
        window.RenderForHostTest(recording, W, height);
        return recording.Rects.Where(rect => IsStroke(rect, colours)).ToList();
    }

    private static bool InsideClip(RecordingDrawingContext.RecordedRect stroke)
    {
        if (stroke.ActiveClip is not { } clip)
            return true;
        const float slack = 1f;
        return clip.W > 0
            && clip.H > 0
            && stroke.X >= clip.X - slack
            && stroke.Y >= clip.Y - slack
            && stroke.X + stroke.W <= clip.X + clip.W + slack
            && stroke.Y + stroke.H <= clip.Y + clip.H + slack;
    }

    private static string Key(RecordingDrawingContext.RecordedRect r) =>
        $"{r.Op}|{r.X}|{r.Y}|{r.W}|{r.H}|{r.Color}|{r.BorderColor}|{r.Thickness}";

    public static TheoryData<string> SweepCases()
    {
        var data = new TheoryData<string>();
        foreach (var type in PublicControlTypes())
        foreach (var (name, _) in CasesOf(type))
            data.Add($"{type.FullName} / {name}");
        return data;
    }

    [Theory]
    [MemberData(nameof(SweepCases))]
    public void a11_every_tab_stop_paints_a_focus_stroke_inside_its_clip_only_when_focus_visible(string caseName)
    {
        var parts = caseName.Split(" / ");
        var type = PublicControlTypes().Single(t => t.FullName == parts[0]);
        var control = CasesOf(type).Single(c => c.Case == parts[1]).Build();
        var (window, height) = Host(control);
        var stops = StopsOf(window);
        if (stops.Count == 0)
            return;

        var failures = new List<string>();
        for (int i = 0; i < stops.Count; i++)
        {
            var stop = stops[i];
            var colours = FocusColours(stop);
            window.SetFocus(stop, focusVisible: true);
            var withRing = Strokes(window, height, colours);
            window.SetFocus(stop, focusVisible: false);
            var withoutRing = Strokes(window, height, colours).Select(Key).ToHashSet();

            var added = withRing.Where(stroke => !withoutRing.Contains(Key(stroke))).ToList();
            var label = $"stop {i} {stop.GetType().Name} ({stop.X},{stop.Y},{stop.Width},{stop.Height})";
            if (added.Count == 0)
                failures.Add($"{label}: no focus-colour stroke appears only while focus-visible");
            else if (!added.Any(InsideClip))
                failures.Add($"{label}: every added stroke lies outside its active clip, first {added[0].ActiveClip}");
        }

        Assert.True(failures.Count == 0, $"{caseName}:\n{string.Join("\n", failures)}");
    }

    [Fact]
    public void a11_guard_every_public_control_type_with_a_tab_stop_is_in_the_sweep_table()
    {
        var unbuildable = new List<string>();
        var withStops = new HashSet<Type>();
        foreach (var type in PublicControlTypes())
        {
            var cases = CasesOf(type).ToList();
            if (cases.Count == 0)
            {
                unbuildable.Add(type.FullName!);
                continue;
            }
            foreach (var (_, build) in cases)
            {
                var (window, _) = Host(build());
                if (StopsOf(window).Count > 0)
                    withStops.Add(type);
            }
        }

        var missing = withStops.Where(t => !SweepContent.StopTypes.Contains(t)).Select(t => t.Name).OrderBy(n => n).ToList();
        var stale = SweepContent.StopTypes.Where(t => !withStops.Contains(t)).Select(t => t.Name).OrderBy(n => n).ToList();
        var problems = new List<string>();
        if (unbuildable.Count > 0)
            problems.Add("no way to build: " + string.Join(", ", unbuildable));
        if (missing.Count > 0)
            problems.Add("has a Tab stop but is not in the table: " + string.Join(", ", missing));
        if (stale.Count > 0)
            problems.Add("in the table but has no Tab stop: " + string.Join(", ", stale));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void a11_every_items_control_is_swept_empty_and_populated()
    {
        foreach (
            var type in new[] { typeof(ListBox), typeof(TreeView), typeof(DataGrid), typeof(TabControl), typeof(CommitGraph) }
        )
        {
            var names = CasesOf(type).Select(c => c.Case).ToList();
            Assert.Contains(names, n => n == "default" || n.StartsWith("empty", StringComparison.Ordinal));
            Assert.Contains(names, n => n.StartsWith("populated", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void a11_the_sweep_is_not_vacuous_a_focus_visible_stop_paints_a_stroke_that_a_pointer_focus_does_not()
    {
        var (window, height) = Host(new Button { Text = "OK", Variant = ButtonVariant.Ghost });
        var stop = Assert.Single(StopsOf(window));
        var colours = FocusColours(stop);

        window.SetFocus(stop, focusVisible: true);
        var withRing = Strokes(window, height, colours).Select(Key).ToHashSet();
        window.SetFocus(stop, focusVisible: false);
        var withoutRing = Strokes(window, height, colours).Select(Key).ToHashSet();

        Assert.NotEmpty(withRing.Except(withoutRing));
        Assert.Empty(withoutRing.Except(withRing));
    }
}

internal static class SweepContent
{
    private static (string, Func<Control>)[] Cases(params (string, Func<Control>)[] cases) => cases;

    private static CommitGraphRow Row(int index) =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"subject {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: false
        );

    private static Menu Menu()
    {
        var menu = new Menu();
        foreach (var title in new[] { "File", "Edit" })
        {
            var top = new MenuItem { Text = title };
            top.Children.Add(new MenuItem { Text = "Item" });
            menu.Items.Add(top);
        }
        return menu;
    }

    private static TreeView Tree()
    {
        var tree = new TreeView();
        var root = new TreeNode { Text = "Root" };
        root.Children.Add(new TreeNode { Text = "Child" });
        tree.Nodes.Add(root);
        return tree;
    }

    private static DataGrid Grid(bool populated)
    {
        var grid = new DataGrid();
        grid.Columns.Add(new DataGridColumn { Header = "Name", Width = 200 });
        if (populated)
            grid.ItemsSource = new List<object> { "Alice", "Bob" };
        return grid;
    }

    private static TabControl Tabs()
    {
        var tabs = new TabControl();
        tabs.AddTab(new TabItem { Header = "One", Content = new Panel() });
        tabs.AddTab(new TabItem { Header = "Two", Content = new Panel() });
        return tabs;
    }

    private static ListBox List(bool showBorder)
    {
        var list = new ListBox { ShowBorder = showBorder };
        list.Items.AddRange(["one", "two"]);
        return list;
    }

    /// <summary>Types whose plain instance holds nothing to ring; each is swept populated instead.</summary>
    public static readonly HashSet<Type> DefaultIsNotSwept =
    [
        typeof(Menu),
        typeof(RadioGroup),
        typeof(Breadcrumb),
        typeof(TimelineStrip),
        typeof(Collapsible),
    ];

    public static readonly Dictionary<Type, (string Case, Func<Control> Build)[]> Variants = new()
    {
        [typeof(Menu)] = Cases(("populated", Menu)),
        [typeof(RadioGroup)] = Cases(("populated", () => new RadioGroup().AddOption("One", "1").AddOption("Two", "2"))),
        [typeof(Breadcrumb)] = Cases(
            ("populated", () => new Breadcrumb { Items = [new BreadcrumbItem("Home"), new BreadcrumbItem("Docs")] })
        ),
        [typeof(TimelineStrip)] = Cases(
            (
                "populated",
                () =>
                    new TimelineStrip
                    {
                        Items =
                        [
                            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
                            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
                        ],
                    }
            )
        ),
        [typeof(Collapsible)] = Cases(
            (
                "populated",
                () =>
                    new Collapsible
                    {
                        Title = "Pane",
                        Content = new Panel { Height = 10 },
                    }
            )
        ),
        [typeof(ListBox)] = Cases(
            ("populated", () => List(showBorder: true)),
            ("populated borderless", () => List(showBorder: false)),
            ("empty borderless", () => new ListBox { ShowBorder = false })
        ),
        [typeof(TreeView)] = Cases(("populated", Tree)),
        [typeof(DataGrid)] = Cases(
            ("empty with a column", () => Grid(populated: false)),
            ("populated", () => Grid(populated: true))
        ),
        [typeof(TabControl)] = Cases(("populated", Tabs)),
        [typeof(CommitGraph)] = Cases(
            ("populated", () => new CommitGraph { Rows = Enumerable.Range(0, 3).Select(Row).ToArray() })
        ),
        [typeof(SegmentedControl)] = Cases(
            (
                "populated",
                () =>
                {
                    var segments = new SegmentedControl();
                    segments.AddItem("One");
                    segments.AddItem("Two");
                    return segments;
                }
            )
        ),
        [typeof(Pagination)] = Cases(("populated", () => new Pagination { TotalPages = 5 })),
        [typeof(ToolBar)] = Cases(
            (
                "populated",
                () =>
                {
                    var bar = new ToolBar();
                    bar.AddButton("Run");
                    bar.AddToggle("Wrap");
                    return bar;
                }
            )
        ),
        [typeof(FilterChipGroup)] = Cases(
            (
                "populated",
                () =>
                {
                    var group = new FilterChipGroup();
                    group.AddChip(new FilterChip { Text = "One" });
                    group.AddChip(new FilterChip { Text = "Two" });
                    return group;
                }
            )
        ),
        [typeof(Accordion)] = Cases(
            (
                "populated",
                () =>
                {
                    var accordion = new Accordion();
                    accordion.AddPane("One", new Panel { Height = 10 }, startOpen: false);
                    accordion.AddPane("Two", new Panel { Height = 10 }, startOpen: false);
                    return accordion;
                }
            )
        ),
        [typeof(Carousel)] = Cases(
            (
                "populated",
                () =>
                {
                    var carousel = new Carousel { Height = 160 };
                    carousel.Add(new Panel());
                    carousel.Add(new Panel());
                    return carousel;
                }
            )
        ),
        [typeof(ComboBox)] = Cases(
            (
                "populated",
                () =>
                {
                    var combo = new ComboBox();
                    combo.Items.AddRange(["one", "two"]);
                    return combo;
                }
            )
        ),
        [typeof(LogView)] = Cases(
            (
                "populated",
                () =>
                {
                    var log = new LogView();
                    log.Append(new LogViewLine(LogViewLevel.Info, "first"));
                    return log;
                }
            )
        ),
        [typeof(GraphPanel)] = Cases(
            ("built with arguments", () => new GraphPanel(GraphPanelPosition.TopLeft, new Panel { Width = 40, Height = 40 }))
        ),
        [typeof(SidebarItem)] = Cases(("built with arguments", () => new SidebarItem(IconKind.House, "Home"))),
        [typeof(SidebarSection)] = Cases(("built with arguments", () => new SidebarSection("Section"))),
        [typeof(SpacerControl)] = Cases(("built with arguments", () => new SpacerControl(8))),
        [typeof(SystemCaptionButton)] = Cases(
            ("built with arguments", () => new SystemCaptionButton(SystemCaptionButtonKind.Close))
        ),
        [typeof(AsyncContent)] = Cases(
            (
                "built by its factory",
                () =>
                {
                    var content = AsyncContent.For<int>(_ => 1, _ => new Label { Text = "done" });
                    // Without a UI thread the swap runs on the load's own thread, under whoever walks the tree meanwhile.
                    Assert.True(SpinWait.SpinUntil(() => content.IsLoaded && content.Children is [Label], 30_000));
                    return content;
                }
            )
        ),
    };

    /// <summary>The public control types that expose at least one Tab stop in some case above.</summary>
    public static readonly HashSet<Type> StopTypes =
    [
        typeof(Accordion),
        typeof(AdornedInput),
        typeof(AlphaSlider),
        typeof(AngleSlider),
        typeof(Breadcrumb),
        typeof(Button),
        typeof(Calendar),
        typeof(Carousel),
        typeof(CascadeSelect),
        typeof(Chart),
        typeof(CheckBox),
        typeof(ClipTimeline),
        typeof(CodeDisplay),
        typeof(Collapsible),
        typeof(ColorPicker),
        typeof(ColorSpectrum),
        typeof(ColorSwatchButton),
        typeof(ComboBox),
        typeof(CommitGraph),
        typeof(DataGrid),
        typeof(DateInput),
        typeof(DatePicker),
        typeof(DiffView),
        typeof(FilterChip),
        typeof(FilterChipGroup),
        typeof(HotkeyInput),
        typeof(HueSlider),
        typeof(ImageInspector),
        typeof(InputGroup),
        typeof(InputOTP),
        typeof(ListBox),
        typeof(LogView),
        typeof(Menu),
        typeof(MergePanes),
        typeof(MergeView),
        typeof(ModelInspector),
        typeof(ModelView),
        typeof(MultiSelect),
        typeof(NodeGraph),
        typeof(NotificationBell),
        typeof(NumberInput),
        typeof(Pagination),
        typeof(PasswordInput),
        typeof(RadioButton),
        typeof(RadioGroup),
        typeof(RangeSlider),
        typeof(RatingGroup),
        typeof(ScrubField),
        typeof(SegmentedControl),
        typeof(Sidebar),
        typeof(SidebarItem),
        typeof(SignaturePad),
        typeof(Slider),
        typeof(SplitButton),
        typeof(Swap),
        typeof(TabControl),
        typeof(TagsInput),
        typeof(Textarea),
        typeof(TextBox),
        typeof(ThemeModeToggle),
        typeof(ThemeSettings),
        typeof(ThemeSwitcher),
        typeof(ThumbnailGrid),
        typeof(TimelineStrip),
        typeof(TimePicker),
        typeof(Toggle),
        typeof(ToggleSwitch),
        typeof(ToolBar),
        typeof(TreeView),
        typeof(WaveformView),
        typeof(WebView),
    ];
}
