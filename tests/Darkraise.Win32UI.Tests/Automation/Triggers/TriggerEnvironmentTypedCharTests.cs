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
}
