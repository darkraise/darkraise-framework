using Darkraise.Web;
using Darkraise.Win32UI.Controls.Web;

namespace Darkraise.Win32UI.Tests;

// The DOM names of a key message's key: the virtual key, and the scan code and repeat of its lParam.
public sealed class WebViewKeysTests
{
    private const WebModifiers Ctrl = WebModifiers.Control;
    private const WebModifiers Shift = WebModifiers.Shift;

    [Theory]
    [InlineData(0x41, 0x1E0001, WebModifiers.None, "a", "KeyA")]
    [InlineData(0x41, 0x1E0001, Ctrl | Shift, "A", "KeyA")]
    [InlineData(0xBF, 0x350001, WebModifiers.None, "/", "Slash")]
    [InlineData(0x37, 0x080001, Shift, "&", "Digit7")]
    [InlineData(0x0D, 0x1C0001, WebModifiers.None, "Enter", "Enter")]
    [InlineData(0x0D, 0x11C0001, WebModifiers.None, "Enter", "NumpadEnter")]
    [InlineData(0x26, 0x1480001, WebModifiers.None, "ArrowUp", "ArrowUp")]
    [InlineData(0x26, 0x0480001, WebModifiers.None, "ArrowUp", "Numpad8")]
    [InlineData(0x11, 0x11D0001, Ctrl, "Control", "ControlRight")]
    [InlineData(0x90, 0x1450001, WebModifiers.None, "NumLock", "NumLock")]
    [InlineData(0x7B, 0x580001, WebModifiers.None, "F12", "F12")]
    [InlineData(0xE2, 0x560001, WebModifiers.None, "Dead", "IntlBackslash")]
    [InlineData(0x20, 0, WebModifiers.None, " ", null)]
    public void A_key_has_its_dom_key_and_code(int virtualKey, int flags, WebModifiers modifiers, string key, string? code)
    {
        WebKeyEvent told = Describe(virtualKey, flags, modifiers)!.Value;

        Assert.Equal((key, code, modifiers, false), (told.Key, told.Code, told.Modifiers, told.IsRepeat));
        Assert.Equal(virtualKey, told.KeyCode);
    }

    [Fact]
    public void A_held_key_repeats_and_its_release_does_not()
    {
        const int Held = 0x401E0001;
        Assert.True(Describe(0x41, Held)!.Value.IsRepeat);
        Assert.False(WebKeys.Describe(0x41, Held, isDown: false, WebModifiers.None, Us)!.Value.IsRepeat);
    }

    // AltGr reaches a window as Ctrl with Alt; a character it makes is typed, not a shortcut.
    [Fact]
    public void AltGr_that_makes_a_character_is_no_modifier()
    {
        WebKeyEvent told = WebKeys
            .Describe(0x51, 0x100001, isDown: true, Ctrl | WebModifiers.Alt | Shift, (_, _) => ("@", true))!
            .Value;

        Assert.Equal(("@", "KeyQ", Shift), (told.Key, told.Code, told.Modifiers));
    }

    // An input method's key and synthesized text: the page hears no key, and gets the text.
    [Theory]
    [InlineData(0xE5)]
    [InlineData(0xE7)]
    public void A_key_without_a_name_is_not_told(int virtualKey) => Assert.Null(Describe(virtualKey, 0));

    private static (string?, bool) Us(int key, int scanCode) => (WebViewHarness.UsKeyboard(key, shift: false), false);

    private static WebKeyEvent? Describe(int virtualKey, int flags, WebModifiers modifiers = WebModifiers.None) =>
        WebKeys.Describe(
            virtualKey,
            flags,
            isDown: true,
            modifiers,
            (key, _) => (WebViewHarness.UsKeyboard(key, (modifiers & Shift) != 0), false)
        );
}
