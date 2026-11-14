using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Input;

public class RegisteredHotkeyTests
{
    const ModifierKeys Unlikely = ModifierKeys.Ctrl | ModifierKeys.Alt | ModifierKeys.Shift;

    static void Press(RegisteredHotkey hotkey) =>
        Assert.True(NativeMethods.PostMessage(hotkey.WindowHandle, (uint)NativeConstants.WM_HOTKEY, hotkey.Id, 0));

    [Fact]
    public void EachOfTwoHotkeys_InOneProcess_CallsItsOwnCallback()
    {
        using var first = new ManualResetEventSlim();
        using var second = new ManualResetEventSlim();
        using var a = RegisteredHotkey.Register(KeyCode.F23, Unlikely, first.Set);
        using var b = RegisteredHotkey.Register(KeyCode.F24, Unlikely, second.Set);

        Press(b);
        Assert.True(second.Wait(TimeSpan.FromSeconds(5)), "the second hotkey's callback never ran");
        Assert.False(first.IsSet);

        Press(a);
        Assert.True(first.Wait(TimeSpan.FromSeconds(5)), "the first hotkey's callback never ran");
    }

    [Fact]
    public void AHotkey_StillFires_AfterTheFirstOneRegisteredIsDisposed()
    {
        using var fired = new ManualResetEventSlim();
        var a = RegisteredHotkey.Register(KeyCode.F23, Unlikely, () => { });
        using var b = RegisteredHotkey.Register(KeyCode.F24, Unlikely, fired.Set);
        a.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();

        Press(b);

        Assert.True(fired.Wait(TimeSpan.FromSeconds(5)));
    }
}
