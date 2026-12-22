using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// Hands the reader what Windows hands a hook; none is installed.
public class LowLevelHookTests
{
    static unsafe KeyboardHookData Read(uint message, uint flags)
    {
        var data = new KBDLLHOOKSTRUCT
        {
            VkCode = (uint)KeyCode.Enter,
            ScanCode = 0x1C,
            Flags = flags,
        };
        return LowLevelHook.ReadKeyboard((nint)message, (nint)(&data));
    }

    // Bit 0 is LLKHF_EXTENDED, bit 4 LLKHF_INJECTED and bit 5 LLKHF_ALTDOWN. Bit 1, a sender of lower integrity, comes
    // only with bit 4.
    [Theory]
    [InlineData(0x00u, false, false, false)]
    [InlineData(0x01u, true, false, false)]
    [InlineData(0x10u, false, true, false)]
    [InlineData(0x12u, false, true, false)]
    [InlineData(0x20u, false, false, true)]
    [InlineData(0x31u, true, true, true)]
    public void TheFlags_TellAnExtendedAndAnInjectedKey_AndAlt(uint flags, bool extended, bool injected, bool alt) =>
        Assert.Equal(
            new KeyboardHookData(KeyCode.Enter, 0x1C, false, alt, injected, extended),
            Read(NativeConstants.WM_KEYDOWN, flags)
        );

    [Theory]
    [InlineData(NativeConstants.WM_KEYDOWN, false)]
    [InlineData(NativeConstants.WM_SYSKEYDOWN, false)]
    [InlineData(NativeConstants.WM_KEYUP, true)]
    [InlineData(NativeConstants.WM_SYSKEYUP, true)]
    public void TheMessage_TellsAReleasedKey(uint message, bool up) => Assert.Equal(up, Read(message, 0).IsKeyUp);
}
