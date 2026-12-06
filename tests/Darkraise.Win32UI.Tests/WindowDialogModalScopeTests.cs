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

    // The caller accepts a window that is enabled or that a dialog already blocks: a second application modal blocks
    // what the first did too, so those windows stay disabled whichever closes first, and a window disabled for
    // another reason is left alone by both.
    [Fact]
    public void StackedApplicationModals_AlsoTargetWhatADialogAlreadyBlocks()
    {
        var main = new WindowDialog();
        var tool = new WindowDialog();
        var disabledElsewhere = new WindowDialog();
        var first = new WindowDialog();
        var second = new WindowDialog();

        var byFirst = WindowDialog.ModalTargets(
            [main, tool, disabledElsewhere, first],
            first,
            main,
            DialogModalScope.Application,
            w => w != disabledElsewhere
        );
        var bySecond = WindowDialog.ModalTargets(
            [main, tool, disabledElsewhere, first, second],
            second,
            first,
            DialogModalScope.Application,
            w => w == first || byFirst.Contains(w)
        );

        Assert.Equal([main, tool], byFirst);
        Assert.Equal([main, tool, first], bySecond);
    }
}
