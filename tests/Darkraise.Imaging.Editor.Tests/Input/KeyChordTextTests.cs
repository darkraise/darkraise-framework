// tests/Darkraise.Imaging.Editor.Tests/Input/KeyChordTextTests.cs
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

public sealed class KeyChordTextTests
{
    [Theory]
    [InlineData("Ctrl+N")]
    [InlineData("Ctrl+Shift+S")]
    [InlineData("Ctrl+Alt+Z")]
    [InlineData("Ctrl+Shift+Alt+E")]
    [InlineData("F12")]
    [InlineData("Ctrl+0")]
    [InlineData("Ctrl++")]
    [InlineData("Ctrl+-")]
    [InlineData("Ctrl+[")]
    [InlineData("Ctrl+;")]
    [InlineData("Shift+Delete")]
    [InlineData("Alt+PageDown")]
    [InlineData("Space")]
    public void Format_RoundTripsThroughParse(string text)
    {
        var chord = KeyChord.Parse(text);

        var formatted = KeyChordText.Format(chord);

        Assert.Equal(chord, KeyChord.Parse(formatted));
    }

    [Theory]
    [InlineData("Ctrl+N", "Ctrl+N")]
    [InlineData("control+shift+s", "Ctrl+Shift+S")]
    [InlineData("alt+ctrl+z", "Ctrl+Alt+Z")] // modifiers always emit Ctrl, then Shift, then Alt
    [InlineData("pgdn", "PageDown")]
    [InlineData("return", "Enter")]
    [InlineData("esc", "Esc")]
    public void Format_UsesTheCanonicalSpelling(string input, string expected) =>
        Assert.Equal(expected, KeyChordText.Format(KeyChord.Parse(input)));

    [Fact]
    public void Format_UnmappedKeyCode_FallsBackToHexRatherThanThrowing()
    {
        // 0x5B is VK_LWIN: reachable from a real key event, absent from KeyChord.Parse's grammar.
        Assert.Equal("Ctrl+VK_5B", KeyChordText.Format(new KeyChord(0x5B, true, false, false)));
    }
}
