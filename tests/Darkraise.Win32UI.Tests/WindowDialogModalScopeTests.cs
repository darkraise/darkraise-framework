using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class WindowDialogModalScopeTests
{
    public WindowDialogModalScopeTests() => ThemeManager.Initialize();

    [Fact]
    public void ModalScope_DefaultsToOwner() => Assert.Equal(DialogModalScope.Owner, new WindowDialog().ModalScope);

    [Fact]
    public void OwnerScope_TargetsTheOwnerWhetherOrNotItIsEnabled()
    {
        var main = new WindowDialog();
        var tool = new WindowDialog();
        var self = new WindowDialog();

        Assert.Equal([main], WindowDialog.ModalTargets([main, tool, self], self, main, DialogModalScope.Owner, _ => true));
        Assert.Equal([main], WindowDialog.ModalTargets([main, tool, self], self, main, DialogModalScope.Owner, _ => false));
        Assert.Empty(WindowDialog.ModalTargets([tool, self], self, null, DialogModalScope.Owner, _ => true));
    }

    [Fact]
    public void ApplicationScope_TargetsEveryEnabledLiveWindowButItself()
    {
        var main = new WindowDialog();
        var tool = new WindowDialog();
        var hidden = new WindowDialog();
        var self = new WindowDialog();

        var targets = WindowDialog.ModalTargets(
            [main, tool, hidden, self],
            self,
            main,
            DialogModalScope.Application,
            w => w != hidden
        );

        Assert.Equal([main, tool], targets);
    }

    // A second application modal targets only what the first left enabled, so its close restores only that.
    [Fact]
    public void StackedApplicationModals_EachRestoresOnlyWhatItDisabled()
    {
        var main = new WindowDialog();
        var tool = new WindowDialog();
        var first = new WindowDialog();
        var second = new WindowDialog();

        var byFirst = WindowDialog.ModalTargets([main, tool, first], first, main, DialogModalScope.Application, _ => true);
        var bySecond = WindowDialog.ModalTargets(
            [main, tool, first, second],
            second,
            first,
            DialogModalScope.Application,
            w => !byFirst.Contains(w)
        );

        Assert.Equal([main, tool], byFirst);
        Assert.Equal([first], bySecond);
    }
}
