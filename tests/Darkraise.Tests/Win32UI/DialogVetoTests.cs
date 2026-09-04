namespace Darkraise.Tests.Win32UI;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The close-veto contract shared by <see cref="Window"/>, <see cref="WindowDialog"/> and
/// <see cref="ModalDialog"/>. Native close gestures arrive only as WM_CLOSE, so these drive
/// <c>HandleMessage</c> on a never-Shown window exactly as <see cref="WindowClosingTests"/> does;
/// the suite's ban is on creating a real HWND, not on calling the message handler.
/// </summary>
[Collection("ThemeManager")]
public class DialogVetoTests
{
    public DialogVetoTests() => ThemeManager.Initialize();

    [Fact]
    public void DialogClosingArgs_CarryTheAttemptedResult()
    {
        var args = new DialogClosingEventArgs(DialogResult.OK);

        Assert.Equal(DialogResult.OK, args.Result);
        Assert.False(args.Cancel);
        Assert.IsAssignableFrom<WindowClosingEventArgs>(args);
    }
}
