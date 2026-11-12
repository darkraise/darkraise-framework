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
}
