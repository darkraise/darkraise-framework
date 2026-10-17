using Darkraise.Win32UI.Automation.Input;

namespace Darkraise.Win32UI.Tests.Automation.Input;

public class KeyExpressionTests
{
    [Theory]
    [InlineData("Ctrl+A", ModifierKeys.Ctrl, KeyCode.A)]
    [InlineData("ctrl+shift+a", ModifierKeys.Ctrl | ModifierKeys.Shift, KeyCode.A)]
    [InlineData("Alt+F4", ModifierKeys.Alt, KeyCode.F4)]
    [InlineData("Win+E", ModifierKeys.Win, KeyCode.E)]
    [InlineData("Control+Del", ModifierKeys.Ctrl, KeyCode.Delete)]
    [InlineData("Enter", ModifierKeys.None, KeyCode.Enter)]
    [InlineData("esc", ModifierKeys.None, KeyCode.Escape)]
    [InlineData("Ctrl++", ModifierKeys.Ctrl, KeyCode.OemPlus)]
    [InlineData("Ctrl+", ModifierKeys.Ctrl, KeyCode.OemPlus)]
    [InlineData("+", ModifierKeys.None, KeyCode.OemPlus)]
    [InlineData("Decimal", ModifierKeys.None, KeyCode.NumPadDecimal)]
    public void ParseCombo_ReadsModifiersAndKey(string keys, ModifierKeys modifiers, KeyCode key)
    {
        Assert.Equal(new KeyComboAction(modifiers, key), KeyExpression.ParseCombo(keys));
    }

    [Fact]
    public void ParseCombo_SingleDigit_IsThatKey()
    {
        Assert.Equal(new KeyComboAction(ModifierKeys.None, (KeyCode)'5'), KeyExpression.ParseCombo("5"));
    }

    [Fact]
    public void ParseCombo_BangPrefix_IsText()
    {
        Assert.Equal(new KeyTextAction("Hello World"), KeyExpression.ParseCombo("!Hello World"));
    }

    [Fact]
    public void ParseCombo_Empty_IsNull()
    {
        Assert.Null(KeyExpression.ParseCombo(""));
    }

    [Fact]
    public void ParseCombo_UnknownKey_Throws()
    {
        Assert.Throws<ArgumentException>(() => KeyExpression.ParseCombo("Foo"));
    }

    [Fact]
    public void ParseSequence_MixedTokens()
    {
        var actions = KeyExpression.ParseSequence("Ctrl+A {Delete 3} \"replacement\" Enter");
        Assert.Equal(
            new KeyAction[]
            {
                new KeyComboAction(ModifierKeys.Ctrl, KeyCode.A),
                new KeyPressAction(KeyCode.Delete, 3),
                new KeyTextAction("replacement"),
                new KeyComboAction(ModifierKeys.None, KeyCode.Enter),
            },
            actions
        );
    }

    [Theory]
    [InlineData("{Tab}", 1)]
    [InlineData("{Tab 0}", 1)]
    [InlineData("{Tab x}", 1)]
    [InlineData("{Tab 4}", 4)]
    [InlineData("{Tab 1000}", 1000)]
    public void ParseSequence_BraceRepeat(string expression, int count)
    {
        Assert.Equal(new KeyAction[] { new KeyPressAction(KeyCode.Tab, count) }, KeyExpression.ParseSequence(expression));
    }

    [Theory]
    [InlineData("{Tab 1001}", "1001")]
    [InlineData("{Enter 99999999999}", "99999999999")]
    [InlineData("{Space 99999999999999999999}", "99999999999999999999")]
    public void ParseSequence_RepeatOverTheCap_Throws(string expression, string count)
    {
        var error = Assert.Throws<ArgumentException>(() => KeyExpression.ParseSequence(expression));
        Assert.Contains(count, error.Message);
        Assert.Contains("1000", error.Message);
    }

    [Fact]
    public void ParseSequence_EscapedQuotes()
    {
        Assert.Equal(new KeyAction[] { new KeyTextAction("say \"hi\"") }, KeyExpression.ParseSequence("\"say \\\"hi\\\"\""));
    }

    [Fact]
    public void ParseSequence_BangToken_IsText()
    {
        Assert.Equal(new KeyAction[] { new KeyTextAction("abc") }, KeyExpression.ParseSequence("!abc"));
    }

    [Fact]
    public void ParseSequence_EmptyQuotes_AddNothing()
    {
        Assert.Empty(KeyExpression.ParseSequence("\"\""));
    }

    [Fact]
    public void ParseSequence_Empty_IsEmpty()
    {
        Assert.Empty(KeyExpression.ParseSequence(""));
    }

    [Fact]
    public void ParseSequence_UnknownKeyAnywhere_Throws()
    {
        Assert.Throws<ArgumentException>(() => KeyExpression.ParseSequence("Ctrl+A {Bogus}"));
    }
}
