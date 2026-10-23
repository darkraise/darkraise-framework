using Darkraise.Win32UI.Automation.Input;

namespace Darkraise.Win32UI.Tests.Automation.Input;

public class KeyCombinationTests
{
    [Theory]
    [InlineData("Ctrl+Alt+S", ModifierKeys.Ctrl | ModifierKeys.Alt, KeyCode.S)]
    [InlineData("control + shift + a", ModifierKeys.Ctrl | ModifierKeys.Shift, KeyCode.A)]
    [InlineData("Win+F13", ModifierKeys.Win, KeyCode.F13)]
    [InlineData("Shift+NumPad1", ModifierKeys.Shift, KeyCode.NumPad1)]
    [InlineData("Ctrl+0", ModifierKeys.Ctrl, KeyCode.D0)]
    [InlineData("F24", ModifierKeys.None, KeyCode.F24)]
    [InlineData("Alt+Backspace", ModifierKeys.Alt, KeyCode.Back)]
    [InlineData("Ctrl+PageDown", ModifierKeys.Ctrl, KeyCode.PageDown)]
    public void TryParse_ReadsModifiersAndKey(string text, ModifierKeys modifiers, KeyCode key)
    {
        Assert.True(KeyCombination.TryParse(text, out var combination));
        Assert.Equal(new KeyCombination(modifiers, key), combination);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+")]
    [InlineData("+S")]
    [InlineData("Ctrl++S")]
    [InlineData("Ctrl+Ctrl+S")]
    [InlineData("Ctrl+S+T")]
    [InlineData("Ctrl+Foo")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Alt+LWin")]
    [InlineData("Ctrl+RControl")]
    [InlineData("Ctrl+None")]
    [InlineData("Ctrl+65")]
    [InlineData("Ctrl+999")]
    public void TryParse_RefusesText_ThatIsNotOneKeyWithModifiers(string? text)
    {
        Assert.False(KeyCombination.TryParse(text, out var combination));
        Assert.Equal(default, combination);
    }

    [Theory]
    [InlineData(ModifierKeys.Ctrl | ModifierKeys.Alt, KeyCode.S, "Ctrl+Alt+S")]
    [InlineData(
        ModifierKeys.Win | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Ctrl,
        KeyCode.F13,
        "Ctrl+Shift+Alt+Win+F13"
    )]
    [InlineData(ModifierKeys.Shift, KeyCode.NumPad1, "Shift+NumPad1")]
    [InlineData(ModifierKeys.Ctrl, KeyCode.D7, "Ctrl+7")]
    [InlineData(ModifierKeys.None, KeyCode.Enter, "Enter")]
    public void ToString_WritesModifiersInOrder_ThenTheKey(ModifierKeys modifiers, KeyCode key, string expected)
    {
        Assert.Equal(expected, new KeyCombination(modifiers, key).ToString());
    }

    [Fact]
    public void EveryKeyThatIsNotAModifier_SurvivesARoundTrip()
    {
        KeyCode[] modifierKeys =
        [
            KeyCode.None,
            KeyCode.Shift,
            KeyCode.Control,
            KeyCode.Alt,
            KeyCode.LWin,
            KeyCode.RWin,
            KeyCode.LShift,
            KeyCode.RShift,
            KeyCode.LControl,
            KeyCode.RControl,
            KeyCode.LAlt,
            KeyCode.RAlt,
        ];
        foreach (var key in Enum.GetValues<KeyCode>().Except(modifierKeys))
        {
            var combination = new KeyCombination(ModifierKeys.Ctrl | ModifierKeys.Win, key);

            Assert.True(KeyCombination.TryParse(combination.ToString(), out var parsed), combination.ToString());
            Assert.Equal(combination, parsed);
        }
    }
}
