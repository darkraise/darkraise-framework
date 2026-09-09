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

    // ── Strict parsing and the round trip (Task 19) ──

    // The storage contract: whatever Format writes, TryParse reads back as the same chord. Run over
    // every shape a keymap can hold, including the slash the old parser had no spelling for.
    [Theory]
    [InlineData(0xBF, true, false, false)] // Ctrl+/ — the line-comment binding
    [InlineData((int)'A', true, true, true)]
    [InlineData(0x70, false, true, false)] // Shift+F1
    [InlineData(0x87, false, false, false)] // F24, the top of the function range
    [InlineData(0x6B, true, false, false)] // Ctrl+NumpadAdd
    [InlineData(0x21, false, false, true)] // Alt+PageUp
    [InlineData(0xBB, true, false, false)] // Ctrl++
    [InlineData(0x03, true, false, false)] // VK_CANCEL — no name, so the escape carries it
    public void Format_RoundTripsThroughTryParse(int key, bool ctrl, bool shift, bool alt)
    {
        var chord = new KeyChord(key, ctrl, shift, alt);
        Assert.True(KeyChord.TryParse(chord.Format(), out var roundTrip));
        Assert.Equal(chord, roundTrip);
    }

    [Fact]
    public void Format_WritesModifiersInOneOrder()
    {
        Assert.Equal("Ctrl+Shift+Alt+K", new KeyChord((int)'K', Ctrl: true, Shift: true, Alt: true).Format());
        Assert.Equal("Ctrl+/", new KeyChord(0xBF, Ctrl: true, Shift: false, Alt: false).Format());
        Assert.Equal("VK3", new KeyChord(0x03, Ctrl: false, Shift: false, Alt: false).Format());
    }

    // Every one of the eight modifier combinations survives the round trip, so no combination is
    // spelled in a way the parser cannot read.
    [Fact]
    public void Format_RoundTripsEveryModifierCombination()
    {
        for (int mask = 0; mask < 8; mask++)
        {
            var chord = new KeyChord((int)'M', (mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0);
            Assert.True(KeyChord.TryParse(chord.Format(), out var roundTrip));
            Assert.Equal(chord, roundTrip);
        }
    }

    // The refusals. A malformed chord must not be interpreted: the last token winning silently is
    // how "Ctrl+A+B" became a binding for B that nobody wrote.
    [Theory]
    [InlineData("Ctrl+A+B")] // two key tokens
    [InlineData("Ctrl+Ctrl+A")] // a repeated modifier
    [InlineData("Shift+Shift+F1")]
    [InlineData("Alt+Alt+X")]
    [InlineData("Ctrl+Zap")] // an unknown name
    [InlineData("Ctrl+Shift")] // modifiers only
    [InlineData("VK0")] // below the escape's range
    [InlineData("VK255")] // above it
    [InlineData("VK999")]
    [InlineData("VKx")] // not a number at all
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void TryParse_RefusesMalformedChords(string? text)
    {
        Assert.False(KeyChord.TryParse(text, out var chord));
        Assert.Equal(default, chord);
    }

    [Fact]
    public void TryParse_ReadsTheNamesAndTheAliases()
    {
        Assert.True(KeyChord.TryParse("ctrl+numpadadd", out var numpad));
        Assert.Equal(new KeyChord(0x6B, Ctrl: true, Shift: false, Alt: false), numpad);
        Assert.True(KeyChord.TryParse("PgDn", out var pageDown));
        Assert.Equal(new KeyChord(0x22, Ctrl: false, Shift: false, Alt: false), pageDown);
        Assert.True(KeyChord.TryParse("Return", out var enter));
        Assert.Equal(new KeyChord(0x0D, Ctrl: false, Shift: false, Alt: false), enter);
        Assert.True(KeyChord.TryParse("Ctrl+=", out var equals));
        Assert.Equal(new KeyChord(0xBB, Ctrl: true, Shift: false, Alt: false), equals);
    }

    // Parse and TryParse are one parser: a string one refuses is a string the other throws on.
    [Theory]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Ctrl+A")]
    public void Parse_ThrowsOnWhatTryParseRefuses(string text)
    {
        Assert.Throws<FormatException>(() => KeyChord.Parse(text));
    }
}
