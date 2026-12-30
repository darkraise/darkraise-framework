using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Triggers;

internal delegate int ToUnicodeCall(uint key, uint scan, byte[] state, char[] buffer, uint flags, nint layout);

/// <summary>Works out the text a low-level keyboard event types under a keyboard layout.</summary>
public static class TypedCharResolver
{
    // ToUnicodeEx resolves the character under the active keyboard layout (US, UK, German, …). Flag 4 leaves the
    // keyboard's pending dead-key state alone: this runs for every key while an autotext trigger exists, in every
    // application, and must not swallow the first half of an accented character.
    const uint LeaveKeyboardStateAlone = 4;

    static readonly KeyCode[] HeldModifiers =
    [
        KeyCode.Shift,
        KeyCode.LShift,
        KeyCode.RShift,
        KeyCode.Control,
        KeyCode.LControl,
        KeyCode.RControl,
        KeyCode.Alt,
        KeyCode.LAlt,
        KeyCode.RAlt,
    ];

    /// <summary>The text <paramref name="data"/> types, or null when it types none.</summary>
    /// <param name="data">The key event.</param>
    /// <param name="isDown">Whether a key is held; answers generic Shift, Control and Alt as well as left and right.</param>
    /// <param name="capsLock">Whether Caps Lock is on.</param>
    /// <param name="layout">The keyboard layout.</param>
    /// <param name="composeDeadKeys">
    /// Whether the calling thread's dead-key state composes with this key. Only a thread that sees every key may pass true.
    /// </param>
    public static string? Resolve(
        KeyboardHookData data,
        Func<KeyCode, bool> isDown,
        bool capsLock,
        nint layout,
        bool composeDeadKeys
    ) => Resolve(data, isDown, capsLock, layout, composeDeadKeys, ToUnicode);

    // The hook runs on a thread that never receives keyboard input, so its own key state (GetKeyboardState) never has a
    // modifier down: the state is built from the desktop's instead.
    internal static string? Resolve(
        KeyboardHookData data,
        Func<KeyCode, bool> isDown,
        bool capsLock,
        nint layout,
        bool composeDeadKeys,
        ToUnicodeCall toUnicode
    )
    {
        if (isDown(KeyCode.LWin) || isDown(KeyCode.RWin))
            return null;
        var keyState = new byte[256];
        foreach (var key in HeldModifiers)
        {
            if (isDown(key))
                keyState[(int)key] = 0x80;
        }
        if (capsLock)
            keyState[(int)KeyCode.CapsLock] = 0x01;
        // Ctrl or Alt alone makes a shortcut, not typing; Ctrl+Alt together is AltGr on the layouts that have it, and
        // types what the layout gives.
        if ((keyState[(int)KeyCode.Control] != 0) != (keyState[(int)KeyCode.Alt] != 0))
            return null;
        var chars = new char[4];
        var flags = composeDeadKeys ? 0 : LeaveKeyboardStateAlone;
        var result = toUnicode((uint)data.Key, data.ScanCode, keyState, chars, flags, layout);
        // Backspace, Tab, Enter and Escape give control characters; the hook handles them as keys.
        if (result < 1 || char.IsControl(chars[0]) || (result > 1 && !composeDeadKeys))
            return null;
        return new string(chars, 0, result);
    }

    /// <summary>
    /// The character a key gives in the window that handles its message, and whether AltGr made it: under the thread's
    /// layout, with Shift, Caps Lock and AltGr as they stand. Ctrl, Alt or a Windows key alone makes a shortcut of the key
    /// and not another character, so it is left out. Null for a dead key.
    /// </summary>
    internal static (string? Text, bool AltGraph) CharacterOf(int virtualKey, int scanCode) =>
        CharacterOf(
            new KeyboardHookData((KeyCode)virtualKey, (uint)scanCode, IsKeyUp: false, IsAltDown: false),
            key => InputState.IsKeyDown((int)key),
            (NativeMethods.GetKeyState((int)KeyCode.CapsLock) & 1) != 0,
            NativeMethods.GetKeyboardLayout(0),
            ToUnicode
        );

    internal static (string? Text, bool AltGraph) CharacterOf(
        KeyboardHookData key,
        Func<KeyCode, bool> isDown,
        bool capsLock,
        nint layout,
        ToUnicodeCall toUnicode
    )
    {
        if (
            isDown(KeyCode.Control)
            && isDown(KeyCode.Alt)
            && Resolve(key, isDown, capsLock, layout, composeDeadKeys: false, toUnicode) is { } composed
        )
            return (composed, true);
        return (Resolve(key, IsShift, capsLock, layout, composeDeadKeys: false, toUnicode), false);

        bool IsShift(KeyCode held) => held is KeyCode.Shift or KeyCode.LShift or KeyCode.RShift && isDown(held);
    }

    /// <summary>
    /// Whether Ctrl+Alt (plus Shift when <paramref name="shift"/>) and <paramref name="virtualKey"/> type a character or
    /// start a dead key under <paramref name="layout"/>: true on an AltGr layout for a key it gives a character.
    /// </summary>
    /// <param name="virtualKey">The virtual-key code.</param>
    /// <param name="shift">Whether Shift is held too.</param>
    /// <param name="layout">The keyboard layout.</param>
    public static bool AltGrTypes(int virtualKey, bool shift, nint layout)
    {
        var keyState = new byte[256];
        keyState[(int)KeyCode.Control] = 0x80;
        keyState[(int)KeyCode.LControl] = 0x80;
        keyState[(int)KeyCode.Alt] = 0x80;
        keyState[(int)KeyCode.RAlt] = 0x80;
        if (shift)
        {
            keyState[(int)KeyCode.Shift] = 0x80;
            keyState[(int)KeyCode.LShift] = 0x80;
        }
        var chars = new char[4];
        var scan = NativeMethods.MapVirtualKeyW((uint)virtualKey, 0);
        var result = ToUnicode((uint)virtualKey, scan, keyState, chars, LeaveKeyboardStateAlone, layout);
        // A negative result is a dead key, which starts a character: it is typing too.
        return result < 0 || (result > 0 && !char.IsControl(chars[0]));
    }

    /// <summary>As <see cref="AltGrTypes(int, bool, nint)"/>, under the calling thread's keyboard layout: on a UI thread, the one the user types with.</summary>
    /// <param name="virtualKey">The virtual-key code.</param>
    /// <param name="shift">Whether Shift is held too.</param>
    public static bool AltGrTypes(int virtualKey, bool shift) =>
        AltGrTypes(virtualKey, shift, NativeMethods.GetKeyboardLayout(0));

    static unsafe int ToUnicode(uint key, uint scan, byte[] state, char[] buffer, uint flags, nint layout)
    {
        fixed (byte* statePointer = state)
        fixed (char* bufferPointer = buffer)
            return NativeMethods.ToUnicodeEx(key, scan, statePointer, bufferPointer, buffer.Length, flags, layout);
    }
}
