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

    [Fact]
    public void StackedApplicationModals_EachRestoresOnlyWhatItDisabled()
    {
        var main = new WindowDialog();
        var tool = new WindowDialog();
        var first = new WindowDialog();
        var second = new WindowDialog();
        var enabled = new HashSet<Window> { main, tool, first, second };

        var byFirst = WindowDialog.ModalTargets([main, tool, first], first, main, DialogModalScope.Application, enabled.Contains);
        foreach (var w in byFirst)
            enabled.Remove(w);
        var bySecond = WindowDialog.ModalTargets(
            [main, tool, first, second],
            second,
            first,
            DialogModalScope.Application,
            enabled.Contains
        );
        foreach (var w in bySecond)
            enabled.Remove(w);
        foreach (var w in bySecond)
            enabled.Add(w);

        Assert.Equal([first], bySecond);
        Assert.DoesNotContain(main, enabled);
        Assert.DoesNotContain(tool, enabled);
        Assert.Contains(first, enabled);
    }
}
