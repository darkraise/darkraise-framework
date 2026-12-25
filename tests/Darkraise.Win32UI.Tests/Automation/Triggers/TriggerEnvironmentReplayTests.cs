using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Input;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// The default Replay, into a recorder: no key reaches the desktop.
[Collection("InputSink")]
public class TriggerEnvironmentReplayTests
{
    [Theory]
    [InlineData(KeyCode.Enter, 0x1Cu, false)]
    [InlineData(KeyCode.Enter, 0x1Cu, true)] // the numeric keypad's
    [InlineData(KeyCode.Home, 0x47u, true)]
    [InlineData(KeyCode.Home, 0x47u, false)] // the numeric keypad's 7 without Num Lock
    [InlineData(KeyCode.A, 0x10u, false)] // on a French keyboard, where Q is on the others
    public void AHeldKey_IsReplayedAsTheHookSawIt(KeyCode key, uint scanCode, bool extended)
    {
        using var sink = new RecordingInputSink();

        TriggerEnvironment.Default.Replay(new KeyboardHookData(key, scanCode, false, false, false, extended));
        TriggerEnvironment.Default.Replay(new KeyboardHookData(key, scanCode, true, false, false, extended));

        var flags = extended ? NativeConstants.KEYEVENTF_EXTENDEDKEY : 0;
        Assert.Equal(
            new[]
            {
                ((ushort)key, (ushort)scanCode, flags),
                ((ushort)key, (ushort)scanCode, flags | NativeConstants.KEYEVENTF_KEYUP),
            },
            sink.Keys.Select(sent => (sent.Vk, sent.Scan, sent.Flags))
        );
    }
}
