using Darkraise.Imaging.Editor.Dialogs;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class TextPromptDialogTests
{
    private static TextPromptDialogViewModel Vm(Func<string, string?>? validate = null) =>
        new(
            "Save preset",
            "Name",
            "",
            validate ?? (s => string.IsNullOrWhiteSpace(s) ? "A preset needs a name." : null)
        );

    [Fact]
    public void AnEmptyName_CannotBeAcceptedAndSaysWhy()
    {
        var vm = Vm();

        Assert.False(vm.CanAccept);
        Assert.Equal("A preset needs a name.", vm.Error);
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

    [Fact]
    public void OptionsStartFromWhatTheCallerSupplied()
    {
        var vm = Vm();
        vm.SetOptions([new("White balance", false), new("Tone", true)]);

        Assert.False(vm.Options[0].Checked);
        Assert.True(vm.Options[1].Checked);
    }
}
