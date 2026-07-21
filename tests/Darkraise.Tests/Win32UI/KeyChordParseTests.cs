namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class KeyChordParseTests
{
    [Fact]
    public void Parse_BareLetter_MapsToVirtualKeyWithNoModifiers()
    {
        // VK_B == (int)'B' == 0x42.
        Assert.Equal(new KeyChord((int)'B', Ctrl: false, Shift: false, Alt: false), KeyChord.Parse("B"));
    }

    [Fact]
    public void Parse_CtrlZ_SetsCtrlAndKey()
    {
        Assert.Equal(new KeyChord((int)'Z', Ctrl: true, Shift: false, Alt: false), KeyChord.Parse("Ctrl+Z"));
    }

    [Theory]
    [InlineData("ctrl+shift+p")]
    [InlineData("Ctrl+Shift+P")]
    [InlineData("CONTROL + SHIFT + P")]
    public void Parse_IsCaseAndWhitespaceInsensitive(string text)
    {
        Assert.Equal(new KeyChord((int)'P', Ctrl: true, Shift: true, Alt: false), KeyChord.Parse(text));
    }

    [Fact]
    public void Parse_FunctionKey_MapsIntoVkFRange()
    {
        // VK_F5 == 0x74.
        Assert.Equal(new KeyChord(0x74, Ctrl: false, Shift: false, Alt: false), KeyChord.Parse("F5"));
    }

    [Fact]
    public void Parse_NamedKey_WithModifier()
    {
        // VK_DELETE == 0x2E.
        Assert.Equal(new KeyChord(0x2E, Ctrl: false, Shift: false, Alt: true), KeyChord.Parse("Alt+Delete"));
    }

    // Distinguishing the exception types (not a bare ThrowsAny) gives the guard teeth: a Parse that let a
    // bad key through, or threw the wrong type, would fail. Blank input is ArgumentException (spec).
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_BlankInput_ThrowsArgumentException(string text)
    {
        Assert.Throws<ArgumentException>(() => KeyChord.Parse(text));
    }

    // A modifier-only string or an unrecognized key token is FormatException (spec).
    [Theory]
    [InlineData("Ctrl+Shift")] // modifiers only, no key token
    [InlineData("Ctrl+Zap")] // unknown multi-char key token
    [InlineData("Nope")] // unknown bare token
    public void Parse_MalformedKey_ThrowsFormatException(string text)
    {
        Assert.Throws<FormatException>(() => KeyChord.Parse(text));
    }

    // The OEM punctuation set already carries [ ] , . ; — the apostrophe was simply missing, which made
    // Ctrl+' unspellable for app shortcut tables.
    [Fact]
    public void Parse_MapsApostropheToOemSeven()
    {
        // VK_OEM_7 == 0xDE.
        Assert.Equal(new KeyChord(0xDE, Ctrl: true, Shift: false, Alt: false), KeyChord.Parse("Ctrl+'"));
    }
}
