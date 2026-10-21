using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class TextPromptDialogTests
{
    private static TextPromptDialogViewModel Vm(Func<string, string?>? validate = null) =>
        new("Save preset", "Name", "", validate ?? (s => string.IsNullOrWhiteSpace(s) ? "A preset needs a name." : null));

    [Fact]
    public void AnEmptyName_CannotBeAcceptedAndSaysWhy()
    {
        var vm = Vm();

        Assert.False(vm.CanAccept);
        Assert.Equal("A preset needs a name.", vm.Error);
    }

    [Fact]
    public void AnEmptyStartingName_ShowsNoMessageUntilTheTextIsEdited()
    {
        var vm = Vm();
        Assert.Null(vm.ShownError);

        vm.Text = "a";
        vm.Text = "";

        Assert.Equal("A preset needs a name.", vm.ShownError);
    }

    [Fact]
    public void APrefilledInvalidName_ShowsItsErrorAtOnce()
    {
        var vm = new TextPromptDialogViewModel("Rename", "Name", "a/b", _ => "A preset name cannot contain /");

        Assert.Equal("A preset name cannot contain /", vm.ShownError);
    }

    [Fact]
    public void AValidName_CanBeAccepted()
    {
        var vm = Vm();
        vm.Text = "Golden hour";

        Assert.True(vm.CanAccept);
        Assert.Null(vm.Error);
    }

    [Fact]
    public void TheValidatorsMessageIsShownVerbatim()
    {
        var vm = Vm(_ => "A preset name cannot contain /");
        vm.Text = "a/b";

        Assert.Equal("A preset name cannot contain /", vm.Error);
    }

    [Fact]
    public void ChangingTheTextRaisesPropertyChangedForErrorAndCanAccept()
    {
        var vm = Vm();
        List<string?> raised = [];
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Text = "ok";

        Assert.Contains(nameof(vm.Error), raised);
        Assert.Contains(nameof(vm.CanAccept), raised);
    }

    private static (Button Ok, ModalDialog Dialog) Open(Window window, string initial, Func<string, string?> validate)
    {
        _ = TextPromptDialog.ShowAsync(window, new TextPromptDialogViewModel("Rename", "Name", initial, validate));
        var dialog = Assert.IsType<ModalDialog>(window.Children[^1]);
        var ok = Assert.IsType<Button>(Assert.IsAssignableFrom<ContainerControl>(dialog.Footer).Children[^1]);
        return (ok, dialog);
    }

    [Fact]
    public void EnterAcceptsAValidName()
    {
        using var window = new Window();
        var (ok, dialog) = Open(window, "Golden hour", _ => null);

        Assert.Same(ok, dialog.DefaultButton);
        Assert.True(ok.Enabled);
    }

    [Fact]
    public void EnterIsDisabledWhileTheNameIsEmpty()
    {
        using var window = new Window();
        var (ok, dialog) = Open(window, "", s => string.IsNullOrWhiteSpace(s) ? "Enter a name." : null);

        Assert.Same(ok, dialog.DefaultButton);
        Assert.False(ok.Enabled);
    }

    [Fact]
    public void AnEmptyPrompt_OpensWithoutAnErrorLine()
    {
        using var window = new Window();
        var (_, dialog) = Open(window, "", s => string.IsNullOrWhiteSpace(s) ? "Enter a name." : null);

        Assert.DoesNotContain(Descendants(dialog).OfType<Label>(), l => l.Text == "Enter a name.");
    }

    private static IEnumerable<Control> Descendants(Control root) =>
        root is ContainerControl container ? container.Children.SelectMany(Descendants).Prepend(root) : [root];

    [Fact]
    public void OptionsStartFromWhatTheCallerSupplied()
    {
        var vm = Vm();
        vm.SetOptions([new("White balance", false), new("Tone", true)]);

        Assert.False(vm.Options[0].Checked);
        Assert.True(vm.Options[1].Checked);
    }
}
