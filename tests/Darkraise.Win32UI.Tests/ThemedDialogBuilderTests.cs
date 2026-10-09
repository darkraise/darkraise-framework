namespace Darkraise.Win32UI.Tests;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ThemedDialogBuilderTests
{
    public ThemedDialogBuilderTests() => ThemeManager.Initialize();

    // The premise the prompt's wiring rests on: Esc typed into a focused text box bubbles through the
    // control tree and never reaches WindowDialog's own key handling, so a bare dialog stays open.
    [Fact]
    public void ABareWindowDialog_IgnoresEnterAndEscapeFromAFocusedTextBox()
    {
        var box = new TextBox();
        var dialog = new WindowDialog
        {
            Title = "t",
            Content = box,
            Buttons = DialogButtons.OKCancel,
        };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);
        router.SetFocus(box, focusVisible: true);
        bool closed = false;
        dialog.Closed += _ => closed = true;

        box.RaiseSubmittedForTest(); // records the absence of a route: with no subscriber, Enter reaches nothing
        Assert.False(box.HandleEscapeKey()); // bubbles the control tree, never reaches the dialog
        Assert.False(closed);
    }

    [Theory]
    [InlineData("Info", "Information", DialogButtons.OK, SemanticVariant.Info)]
    [InlineData("Warning", "Warning", DialogButtons.OK, SemanticVariant.Warning)]
    [InlineData("Error", "Error", DialogButtons.OK, SemanticVariant.Destructive)]
    [InlineData("Confirm", "Confirm", DialogButtons.YesNo, SemanticVariant.Default)]
    public void EachEntryPoint_BuildsItsDefaults(string kind, string defaultTitle, DialogButtons buttons, SemanticVariant variant)
    {
        var entry = Enum.Parse<ThemedDialogs.ThemedMessage>(kind);

        var untitled = ThemedDialogs.BuildMessage(entry, "Body", null);
        var titled = ThemedDialogs.BuildMessage(entry, "Body", "Own title");

        Assert.Equal(defaultTitle, untitled.Title);
        Assert.Equal("Own title", titled.Title);
        Assert.Equal("Body", untitled.Message);
        Assert.Equal(buttons, untitled.Buttons);
        Assert.Equal(variant, untitled.Variant);
    }

    [Theory]
    [InlineData(DialogResult.Yes, true)]
    [InlineData(DialogResult.No, false)]
    [InlineData(DialogResult.Cancel, false)]
    [InlineData(DialogResult.OK, false)]
    [InlineData(DialogResult.None, false)]
    public void Confirm_IsTrueOnlyForYes(DialogResult result, bool expected) =>
        Assert.Equal(expected, MessageDialog.IsYes(result));

    [Theory]
    [InlineData(MessageIcon.None, SemanticVariant.Default)]
    [InlineData(MessageIcon.Information, SemanticVariant.Info)]
    [InlineData(MessageIcon.Warning, SemanticVariant.Warning)]
    [InlineData(MessageIcon.Error, SemanticVariant.Destructive)]
    [InlineData(MessageIcon.Question, SemanticVariant.Default)]
    public void VariantFor_MapsEveryIcon(MessageIcon icon, SemanticVariant expected) =>
        Assert.Equal(expected, MessageDialog.VariantFor(icon));

    [Theory]
    [InlineData(DialogButtons.OK)]
    [InlineData(DialogButtons.OKCancel)]
    [InlineData(DialogButtons.YesNo)]
    [InlineData(DialogButtons.YesNoCancel)]
    public void Build_CarriesTitleMessageButtonsAndVariant(DialogButtons buttons)
    {
        var dialog = MessageDialog.Build("Saved.", "Done", buttons, MessageIcon.Warning);

        Assert.Equal("Done", dialog.Title);
        Assert.Equal("Saved.", dialog.Message);
        Assert.Equal(buttons, dialog.Buttons);
        Assert.Equal(SemanticVariant.Warning, dialog.Variant);
        Assert.Null(dialog.Content);
    }

    [Fact]
    public void Prompt_SeedsTheDefaultValue()
    {
        var prompt = InputDialog.Build("Name?", "New file", "untitled.txt");

        Assert.Equal("New file", prompt.Dialog.Title);
        Assert.Equal("untitled.txt", prompt.Input.Text);
        Assert.Equal(DialogButtons.OKCancel, prompt.Dialog.Buttons);
    }

    [Fact]
    public void Prompt_Submitted_AcceptsWithTheText()
    {
        var prompt = InputDialog.Build("Name?", "New file", "a.txt");
        prompt.Input.Text = "b.txt";
        DialogResult? closedWith = null;
        prompt.Dialog.Closed += r => closedWith = r;

        prompt.Input.RaiseSubmittedForTest();

        Assert.Equal(DialogResult.OK, closedWith);
        Assert.Equal("b.txt", InputDialog.ResultFor(prompt.Dialog.Result, prompt.Input));
    }

    [Fact]
    public void Prompt_Cancelled_DismissesWithNull()
    {
        var prompt = InputDialog.Build("Name?", "New file", "a.txt");
        DialogResult? closedWith = null;
        prompt.Dialog.Closed += r => closedWith = r;

        Assert.True(prompt.Input.HandleEscapeKey());

        Assert.Equal(DialogResult.Cancel, closedWith);
        Assert.Null(InputDialog.ResultFor(prompt.Dialog.Result, prompt.Input));
    }

    [Fact]
    public void Prompt_TitleBarClose_DismissesWithNull()
    {
        var prompt = InputDialog.Build("Name?", "New file", "a.txt");

        Assert.True(prompt.Dialog.RequestClose());

        Assert.Equal(DialogResult.Cancel, prompt.Dialog.Result);
        Assert.Null(InputDialog.ResultFor(prompt.Dialog.Result, prompt.Input));
    }

    [Fact]
    public void Prompt_AClosingVeto_HoldsAgainstSubmitted()
    {
        var prompt = InputDialog.Build("Name?", "New file", "a.txt");
        prompt.Dialog.Closing += args => args.Cancel = true;
        bool closed = false;
        prompt.Dialog.Closed += _ => closed = true;

        prompt.Input.RaiseSubmittedForTest();

        Assert.False(closed);
    }
}
