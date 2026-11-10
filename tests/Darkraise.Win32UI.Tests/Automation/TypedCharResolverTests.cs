using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation;

public sealed class TypedCharResolverTests
{
    static readonly KeyboardHookData E = new(KeyCode.E, 0x12, false, false);

    sealed class Native(int result, string text = "")
    {
        public uint? Flags { get; private set; }

        public int Call(uint key, uint scan, byte[] state, char[] buffer, uint flags, nint layout)
        {
            Flags = flags;
            text.CopyTo(0, buffer, 0, text.Length);
            return result;
        }
    }

    static string? Resolve(Native native, bool compose, Func<KeyCode, bool>? isDown = null) =>
        TypedCharResolver.Resolve(E, isDown ?? (_ => false), false, 0, compose, native.Call);

    [Theory]
    [InlineData(false, 4u)]
    [InlineData(true, 0u)]
    public void OnlyComposing_LetsTheThreadKeepItsDeadKeyState(bool compose, uint flags)
    {
        var native = new Native(1, "e");

        Assert.Equal("e", Resolve(native, compose));
        Assert.Equal(flags, native.Flags);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeadKeyItself_ResolvesToNothing(bool compose) => Assert.Null(Resolve(new Native(-1, "´"), compose));

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "´x")]
    public void TwoCharacters_AreKeptOnlyWhenComposing(bool compose, string? expected) =>
        Assert.Equal(expected, Resolve(new Native(2, "´x"), compose));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AControlCharacter_ResolvesToNothing(bool compose) => Assert.Null(Resolve(new Native(1, "\r"), compose));

    [Fact]
    public void AWinKeyHeld_NeverAsksTheLayout()
    {
        var native = new Native(1, "e");

        Assert.Null(Resolve(native, true, key => key == KeyCode.LWin));
        Assert.Null(native.Flags);
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    [InlineData(true, true, "e")]
    public void CtrlOrAltAlone_IsAShortcut_ButBothAreAltGr(bool control, bool alt, string? expected) =>
        Assert.Equal(
            expected,
            Resolve(new Native(1, "e"), false, key => (key == KeyCode.Control && control) || (key == KeyCode.Alt && alt))
        );
}
