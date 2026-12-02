using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// modals.md: a WindowDialog opens on its nominated InitialFocusButton, else its first enabled, visible, writable
/// text field in Tab order, else its safest button (Cancel where present, else the default); a ModalDialog opens on
/// the first focusable body control, else its default footer button.
/// </summary>
[Collection("ThemeManager")]
public class DialogInitialFocusTests
{
    public DialogInitialFocusTests() => ThemeManager.Initialize();

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private static (InputRouter Router, ModalDialog Dialog) Open(Action<ModalDialog> configure)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        configure(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        return (router, dialog);
    }

    [Theory]
    [InlineData(DialogButtons.OK, "OK")]
    [InlineData(DialogButtons.OKCancel, "Cancel")]
    [InlineData(DialogButtons.YesNo, "Yes")]
    [InlineData(DialogButtons.YesNoCancel, "Cancel")]
    public void AWindowDialogPreset_TargetsItsSafestButton(DialogButtons buttons, string expected)
    {
        var dialog = new WindowDialog { Buttons = buttons };

        Assert.Equal(expected, (dialog.InitialFocusTarget() as Button)?.Text);
    }

    [Fact]
    public void AWindowDialogWithNoButtons_TargetsNothing()
    {
        var dialog = new WindowDialog { Buttons = null };

        Assert.Null(dialog.InitialFocusTarget());
    }

    [Theory]
    [InlineData(true, true, "Discard")]
    [InlineData(false, true, "Save")]
    [InlineData(true, false, "Save")]
    public void ACustomFooter_TargetsItsCancelButton_ElseItsDefault(bool nominateCancel, bool cancelEnabled, string expected)
    {
        var save = new Button { Text = "Save" };
        var discard = new Button { Text = "Discard", Enabled = cancelEnabled };
        var row = new Panel();
        row.Add(discard);
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = nominateCancel ? discard : null,
        };

        Assert.Equal(expected, (dialog.InitialFocusTarget() as Button)?.Text);
    }

    [Theory]
    [InlineData(true, "Save")]
    [InlineData(false, "Cancel")]
    public void ANominatedInitialFocusButton_WinsOverCancel_WhileItIsEnabled(bool saveEnabled, string expected)
    {
        var save = new Button { Text = "Save", Enabled = saveEnabled };
        var cancel = new Button { Text = "Cancel" };
        var row = new Panel();
        row.Add(save);
        row.Add(cancel);
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = cancel,
            InitialFocusButton = save,
        };

        Assert.Equal(expected, (dialog.InitialFocusTarget() as Button)?.Text);
    }

    [Fact]
    public void AFooterAssignedAfterAPreset_DoesNotTargetTheDiscardedPresetButton()
    {
        var save = new Button { Text = "Save" };
        var row = new Panel();
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            Footer = row,
            DefaultButton = save,
        };

        Assert.Same(save, dialog.InitialFocusTarget());
    }

    [Fact]
    public void PlaceInitialFocus_FocusesTheTargetWithTheRing()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        dialog.PlaceInitialFocus();

        var focused = Assert.IsType<Button>(router.FocusedControl);
        Assert.Equal("Cancel", focused.Text);
        Assert.True(focused.IsFocusVisible);
    }

    [Fact]
    public void AModalDialog_OpensOnItsFirstBodyControl_EvenWhenTheFooterWasAssignedFirst()
    {
        var body = new FocusProbe();
        var footerButton = new Button { Text = "Close" };
        var row = new Panel();
        row.Add(footerButton);
        var (router, _) = Open(d =>
        {
            d.Footer = row;
            d.Content = body;
        });

        Assert.Same(body, router.FocusedControl);
    }

    [Fact]
    public void AModalDialogWithNoFocusableBody_OpensOnItsDefaultButton()
    {
        var (router, dialog) = Open(d =>
        {
            d.Content = new Label { Text = "Publish the draft?" };
            d.Buttons = DialogButtons.OKCancel;
            d.ConfirmText = "Publish";
        });

        Assert.Same(dialog.DefaultButton, router.FocusedControl);
    }

    [Fact]
    public void AModalDialogWithNeither_OpensOnTheDialogItself()
    {
        var close = new Button { Text = "Close" };
        var row = new Panel();
        row.Add(close);
        var (router, dialog) = Open(d =>
        {
            d.Content = new Label { Text = "Done." };
            d.Footer = row;
        });

        // ModalDialog is focusable, so the scope's own first-focusable walk lands on the dialog.
        Assert.Same(dialog, router.FocusedControl);
    }

    private static Panel Body(params Control[] controls)
    {
        var body = new Panel { Layout = new StackLayout(Orientation.Vertical) };
        foreach (var control in controls)
            body.Add(control);
        return body;
    }

    private static WindowDialog Opened(Control body, DialogButtons? buttons = DialogButtons.OKCancel, bool modal = true)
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADialogWithATextField_OpensInTheFirstWritableOne(bool multiline)
    {
        var first = Field(multiline);
        var dialog = Opened(Body(new Label { Text = "Name" }, new CheckBox { Text = "Track" }, first, Field(multiline)));

        Assert.Same(first, dialog.FocusedControl);
        Assert.True(first.IsFocusVisible);
    }

    [Theory]
    [InlineData("read-only")]
    [InlineData("disabled")]
    [InlineData("hidden")]
    public void SkippedFields_DoNotTakeTheInitialFocus(string skipped)
    {
        var field = skipped switch
        {
            "read-only" => new TextBox { IsReadOnly = true },
            "disabled" => new TextBox { Enabled = false },
            _ => new TextBox { Visible = false },
        };
        var writable = new TextBox();
        var dialog = Opened(Body(field, writable));

        Assert.Same(writable, dialog.FocusedControl);
    }

    [Fact]
    public void SkippedFields_ChoiceControlsNeverTakeTheInitialFocus()
    {
        var combo = new ComboBox();
        combo.Items.AddRange(["one", "two"]);
        var list = new ListBox();
        list.Items.AddRange(["one", "two"]);
        var dialog = Opened(
            Body(new CheckBox { Text = "Check" }, combo, new RadioGroup().AddOption("One", "1").AddOption("Two", "2"), list)
        );

        Assert.Equal("Cancel", FocusedButtonText(dialog));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InitialFocusButton_WinsOverTheTextField(bool okEnabled)
    {
        var ok = new Button { Text = "OK", Enabled = okEnabled };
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

        Assert.Same(okEnabled ? ok : field, dialog.FocusedControl);
    }

    // A button reached through the dialog's own tree: a stale preset button detached by a rebuild has no path here.
    private static Button LiveButton(Control root, string text) =>
        FindButton(root, text) ?? throw new Xunit.Sdk.XunitException($"No live button \"{text}\" in the dialog.");

    private static Button? FindButton(Control control, string text)
    {
        if (control is Button { } button && button.Text == text)
            return button;
        if (control is not ContainerControl container)
            return null;
        foreach (var child in container.Children)
            if (FindButton(child, text) is { } found)
                return found;
        return null;
    }

    [Theory]
    [InlineData(DialogResult.OK, "Push")]
    [InlineData(DialogResult.Cancel, "Cancel")]
    public void AnInitialFocusResult_OpensOnThatPresetButton(DialogResult result, string expected)
    {
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            ConfirmText = "Push",
            InitialFocusResult = result,
            Content = Body(new TextBox { Text = "main" }),
        };

        dialog.OpenForHostTest();

        var button = LiveButton(dialog, expected);
        Assert.Same(button, dialog.FocusedControl);
        Assert.True(button.IsFocusVisible);
    }

    [Theory]
    [InlineData("default disabled")]
    [InlineData("no such preset button")]
    [InlineData("custom footer after the preset")]
    public void AnInitialFocusResult_IsSkippedWhenItsButtonIsUnavailable(string unavailable)
    {
        var field = new TextBox();
        var dialog = new WindowDialog { Content = Body(field) };
        switch (unavailable)
        {
            case "default disabled":
                dialog.Buttons = DialogButtons.OKCancel;
                dialog.DefaultButtonEnabled = false;
                dialog.InitialFocusResult = DialogResult.OK;
                break;
            case "no such preset button":
                dialog.Buttons = DialogButtons.OK;
                dialog.InitialFocusResult = DialogResult.Cancel;
                break;
            default:
                dialog.Buttons = DialogButtons.OKCancel;
                dialog.InitialFocusResult = DialogResult.OK;
                var close = new Button { Text = "Close" };
                var row = new Panel();
                row.Add(close);
                dialog.Footer = row;
                dialog.CancelButton = close;
                dialog.Buttons = null;
                break;
        }

        dialog.OpenForHostTest();

        Assert.Same(field, dialog.FocusedControl);
    }

    [Fact]
    public void AnInitialFocusResult_SurvivesAContentRebuild()
    {
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            InitialFocusResult = DialogResult.OK,
            Content = Body(new TextBox()),
        };
        dialog.ConfirmText = "Save";

        dialog.OpenForHostTest();

        Assert.Same(LiveButton(dialog, "Save"), dialog.FocusedControl);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInitialFocusButton_WinsOverAnInitialFocusResult(bool browseEnabled)
    {
        var browse = new Button { Text = "Browse", Enabled = browseEnabled };
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            InitialFocusResult = DialogResult.OK,
            InitialFocusButton = browse,
            Content = Body(new TextBox(), browse),
        };

        dialog.OpenForHostTest();

        Assert.Same(browseEnabled ? browse : LiveButton(dialog, "OK"), dialog.FocusedControl);
    }

    private sealed class NotesBox : TextBox
    {
        protected override bool IsMultiline => true;
    }

    [Fact]
    public void AMultiLineTextBoxSubclass_OpensWithTheCaretAtTheStart()
    {
        var notes = new NotesBox { Text = "first line" };
        Opened(Body(notes));

        Assert.Equal((0, 0), notes.PendingSelectionForTest);
    }

    [Fact]
    public void AnOnShownFocusCall_WinsOverTheInitialField()
    {
        var first = new TextBox();
        var second = new TextBox();
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Content = Body(first, second) };
        Control? focusedBeforeOnShown = null;

        Darkraise.Win32UI.Dialogs.DialogModalHost.Open(
            dialog,
            dialog.OpenForHostTest,
            () =>
            {
                focusedBeforeOnShown = dialog.FocusedControl;
                dialog.SetFocus(second, focusVisible: true);
            }
        );

        Assert.Same(first, focusedBeforeOnShown);
        Assert.Same(second, dialog.FocusedControl);
    }

    [Fact]
    public void PrefilledText_IsSelectedOnlyInASingleLineField()
    {
        var box = new TextBox { Text = "feature/login" };
        var dialog = Opened(Body(box));
        Assert.Equal((0, 13), box.PendingSelectionForTest);

        var area = new Textarea { Text = "first line\nsecond line" };
        Opened(Body(area));
        Assert.Equal((0, 0), area.PendingSelectionForTest);

        box.Select(3, 0);
        Assert.NotSame(box, dialog.MoveFocusForHostTest()!.Value.Control);
        dialog.SetFocus(box, focusVisible: true);
        Assert.Equal((3, 3), box.PendingSelectionForTest);
    }

    [Fact]
    public void Enter_InTheInitialField_RunsTheDefaultActionOnlyWhereItShould()
    {
        var single = Opened(Body(new TextBox()));
        DialogResult? singleResult = null;
        single.Closed += result => singleResult = result;

        Assert.True(Assert.IsType<TextBox>(single.FocusedControl).HandleEnterKeyDown(shift: false, ctrl: false));
        Assert.Equal(DialogResult.OK, singleResult);

        var multi = Opened(Body(new Textarea()));
        DialogResult? multiResult = null;
        multi.Closed += result => multiResult = result;
        var area = Assert.IsType<Textarea>(multi.FocusedControl);

        Assert.False(area.HandleEnterKeyDown(shift: false, ctrl: false));
        Assert.Null(multiResult);
        Assert.True(area.HandleEnterKeyDown(shift: false, ctrl: true));
        Assert.Equal(DialogResult.OK, multiResult);
    }

    [Fact]
    public void ANonModalWindowDialog_FollowsTheSameRule()
    {
        var field = new TextBox();
        var withField = Opened(Body(field), modal: false);
        var withoutField = Opened(Body(new Label { Text = "Nothing to type" }), modal: false);

        Assert.Same(field, withField.FocusedControl);
        Assert.Equal("Cancel", FocusedButtonText(withoutField));
    }
}
