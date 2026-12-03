using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class WindowDialogModalityTests
{
    public WindowDialogModalityTests() => ThemeManager.Initialize();

    [Fact]
    public void ADialog_IsModalByDefault_AndDisablesALiveOwner()
    {
        var dialog = new WindowDialog();

        Assert.True(dialog.IsModal);
        Assert.True(dialog.DisablesOwner(ownerExists: true));
        Assert.False(dialog.DisablesOwner(ownerExists: false));
    }

    [Fact]
    public void ANonModalDialog_LeavesItsOwnerEnabled()
    {
        var dialog = new WindowDialog { IsModal = false };

        Assert.False(dialog.DisablesOwner(ownerExists: true));
    }

    [Fact]
    public void Forward_targets_the_enabled_end_of_the_blocking_chain()
    {
        var window = new Window();
        var first = new WindowDialog();
        var second = new WindowDialog();
        window.BlockingDialog = first;
        first.BlockingDialog = second;

        var target = ModalForwarding.Target(window, minimized: false, w => w == second, _ => true);

        Assert.Same(second, target);
    }

    [Fact]
    public void A_minimized_window_forwards_only_on_leaving_minimized()
    {
        var window = new Window();
        var dialog = new WindowDialog();
        window.BlockingDialog = dialog;

        Assert.Null(ModalForwarding.Target(window, minimized: true, w => w == dialog, _ => true));
        Assert.Same(dialog, ModalForwarding.Target(window, minimized: false, w => w == dialog, _ => true));
    }

    [Fact]
    public void A_forward_is_dropped_at_delivery_when_the_window_is_no_longer_blocked()
    {
        var window = new Window();
        var dialog = new WindowDialog();
        window.BlockingDialog = dialog;

        Assert.Null(ModalForwarding.Target(window, minimized: false, w => w == dialog, _ => false));

        window.BlockingDialog = null;
        Assert.Null(ModalForwarding.Target(window, minimized: false, w => w == dialog, _ => true));
    }

    [Fact]
    public void An_enabled_window_never_forwards()
    {
        var window = new Window();
        var dialog = new WindowDialog();
        window.BlockingDialog = dialog;

        Assert.Null(ModalForwarding.Target(window, minimized: false, _ => true, _ => true));
    }
}
