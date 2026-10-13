using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// A WindowDialog offers Enter and Escape to its preview hooks before it acts on them, like every
/// other key and every other window.
/// </summary>
// UiZoom, not ThemeManager: these tests dispatch a WM_KEYDOWN, which consults the static app hook
// that AppPreviewKeyDownTests sets, so they run in the collection that never runs beside another.
[Collection("UiZoom")]
public class WindowDialogPreviewKeyTests
{
    public WindowDialogPreviewKeyTests() => ThemeManager.Initialize();

    private static WindowDialog WiredDialog()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.SetInputRouterForTest(new InputRouter(dialog));
        return dialog;
    }

    [Theory]
    [InlineData(0x0D)]
    [InlineData(0x1B)]
    public void AHook_IsOfferedTheKeyAndCanSwallowIt(int key)
    {
        var dialog = WiredDialog();
        var seen = new List<int>();
        dialog.PreviewKeyDown += chord =>
        {
            seen.Add(chord.KeyCode);
            return true;
        };

        dialog.HandleMessage(NativeConstants.WM_KEYDOWN, (IntPtr)key, IntPtr.Zero);

        Assert.Equal(new[] { key }, seen);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Theory]
    [InlineData(0x0D, DialogResult.OK)]
    [InlineData(0x1B, DialogResult.Cancel)]
    public void AHookThatDeclines_LetsTheDialogAct(int key, DialogResult expected)
    {
        var dialog = WiredDialog();
        dialog.PreviewKeyDown += _ => false;

        dialog.HandleMessage(NativeConstants.WM_KEYDOWN, (IntPtr)key, IntPtr.Zero);

        Assert.Equal(expected, dialog.Result);
    }
}
