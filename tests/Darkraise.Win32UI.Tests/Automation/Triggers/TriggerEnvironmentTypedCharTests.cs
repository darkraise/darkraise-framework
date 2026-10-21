using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// The default resolver asks the operating system, unlike the fake the other autotext tests pass.
public class TriggerEnvironmentTypedCharTests
{
    [Fact]
    public void TheDefaultResolver_ReadsALetterKeyAsTheLetterTheLayoutGives()
    {
        var typed = TriggerEnvironment.Default.TypedChar(new KeyboardHookData(KeyCode.A, 0x1E, false, false));

        Assert.True(typed is { } c && char.IsLetter(c), $"the A key resolved to {typed?.ToString() ?? "no character"}");
    }

    [Fact]
    public void TheDefaultResolver_ReadsNoCharacterForAKeyThatTypesNone()
    {
        Assert.Null(TriggerEnvironment.Default.TypedChar(new KeyboardHookData(KeyCode.F1, 0x3B, false, false)));
    }

    const uint ScanA = 0x1E;
    const uint ScanD1 = 0x02;
    const uint ScanBack = 0x0E;

    static char? Resolve(KeyCode key, uint scanCode, bool capsLock = false, params KeyCode[] down) =>
        TriggerEnvironment.ResolveTypedChar(new KeyboardHookData(key, scanCode, false, false), down.Contains, capsLock);

    [Fact]
    public void Shift_AndCapsLock_EachTypeTheCapital_AndTogetherTheSmallLetter()
    {
        Assert.True(Resolve(KeyCode.A, ScanA) is { } plain && char.IsLower(plain), $"A gave {Resolve(KeyCode.A, ScanA)}");
        Assert.True(Resolve(KeyCode.A, ScanA, false, KeyCode.Shift, KeyCode.LShift) is { } shifted && char.IsUpper(shifted));
        Assert.True(Resolve(KeyCode.A, ScanA, capsLock: true) is { } caps && char.IsUpper(caps));
        Assert.True(Resolve(KeyCode.A, ScanA, true, KeyCode.Shift, KeyCode.LShift) is { } both && char.IsLower(both));
    }

    [Fact]
    public void Shift_ChangesWhatADigitKeyTypes() =>
        Assert.NotEqual(Resolve(KeyCode.D1, ScanD1), Resolve(KeyCode.D1, ScanD1, false, KeyCode.Shift, KeyCode.LShift));

    [Theory]
    [InlineData(KeyCode.Control, KeyCode.LControl)]
    [InlineData(KeyCode.Alt, KeyCode.LAlt)]
    [InlineData(KeyCode.LWin, KeyCode.LWin)]
    public void AKeyPressedWithCtrlAltOrWin_TypesNoCharacter(KeyCode modifier, KeyCode side) =>
        Assert.Null(Resolve(KeyCode.A, ScanA, false, modifier, side));

    [Fact]
    public void Backspace_TypesNoCharacter() => Assert.Null(Resolve(KeyCode.Back, ScanBack));
}
