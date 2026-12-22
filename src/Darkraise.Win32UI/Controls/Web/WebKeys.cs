using Darkraise.Web;

namespace Darkraise.Win32UI.Controls.Web;

// Names a key for the page as browsers do: its DOM key from the virtual key or, for a character key, from the keyboard
// layout, and its DOM code from the scan code.
internal static class WebKeys
{
    // The character a key gives under the layout, and whether AltGr made it, which Windows reports as Ctrl with Alt.
    internal delegate (string? Text, bool AltGraph) CharacterOf(int virtualKey, int scanCode);

    // The scan codes 0x01 to 0x58 without the extended bit; "-" for one no keyboard sends.
    private static readonly string[] Codes = (
        "Escape Digit1 Digit2 Digit3 Digit4 Digit5 Digit6 Digit7 Digit8 Digit9 Digit0 Minus Equal Backspace Tab "
        + "KeyQ KeyW KeyE KeyR KeyT KeyY KeyU KeyI KeyO KeyP BracketLeft BracketRight Enter ControlLeft "
        + "KeyA KeyS KeyD KeyF KeyG KeyH KeyJ KeyK KeyL Semicolon Quote Backquote ShiftLeft Backslash "
        + "KeyZ KeyX KeyC KeyV KeyB KeyN KeyM Comma Period Slash ShiftRight NumpadMultiply AltLeft Space CapsLock "
        + "F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 Pause ScrollLock Numpad7 Numpad8 Numpad9 NumpadSubtract "
        + "Numpad4 Numpad5 Numpad6 NumpadAdd Numpad1 Numpad2 Numpad3 Numpad0 NumpadDecimal - - IntlBackslash F11 F12"
    ).Split(' ');

    // Null for a key the page is not told of: one an input method took, text sent without a key, or one with no name.
    // The flags are the key message's lParam, 0 when the key came without one.
    internal static WebKeyEvent? Describe(
        int virtualKey,
        nint flags,
        bool isDown,
        WebModifiers modifiers,
        CharacterOf characterOf
    )
    {
        int scanCode = (int)((flags >> 16) & 0xFF);
        string? key = NameOf(virtualKey);
        if (key is null)
        {
            if (!IsCharacterKey(virtualKey))
                return null;
            (string? text, bool altGraph) = characterOf(virtualKey, scanCode);
            // A character key that gives none is a dead key: an accent waiting for its letter.
            key = text ?? "Dead";
            if (altGraph)
                modifiers &= ~(WebModifiers.Control | WebModifiers.Alt);
        }
        return new WebKeyEvent(key, modifiers)
        {
            Code = CodeOf(scanCode, extended: (flags & (1 << 24)) != 0),
            KeyCode = virtualKey,
            IsRepeat = isDown && Window.IsKeyRepeat(flags),
        };
    }

    // Letters, digits, the number pad's digits and operators, and the layout's own keys.
    private static bool IsCharacterKey(int virtualKey) =>
        virtualKey is >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xE2;

    private static string? NameOf(int virtualKey) =>
        virtualKey switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0C => "Clear",
            0x0D => "Enter",
            0x10 => "Shift",
            0x11 => "Control",
            0x12 => "Alt",
            0x13 => "Pause",
            0x14 => "CapsLock",
            0x1B => "Escape",
            0x20 => " ",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "ArrowLeft",
            0x26 => "ArrowUp",
            0x27 => "ArrowRight",
            0x28 => "ArrowDown",
            0x2C => "PrintScreen",
            0x2D => "Insert",
            0x2E => "Delete",
            0x5B or 0x5C => "Meta",
            0x5D => "ContextMenu",
            >= 0x70 and <= 0x87 => $"F{virtualKey - 0x6F}",
            0x90 => "NumLock",
            0x91 => "ScrollLock",
            _ => null,
        };

    internal static string? CodeOf(int scanCode, bool extended)
    {
        if (!extended)
            return scanCode >= 1 && scanCode <= Codes.Length && Codes[scanCode - 1] is not "-" and var code ? code : null;
        return scanCode switch
        {
            0x1C => "NumpadEnter",
            0x1D => "ControlRight",
            0x35 => "NumpadDivide",
            0x37 => "PrintScreen",
            0x38 => "AltRight",
            0x45 => "NumLock",
            0x46 => "Pause",
            0x47 => "Home",
            0x48 => "ArrowUp",
            0x49 => "PageUp",
            0x4B => "ArrowLeft",
            0x4D => "ArrowRight",
            0x4F => "End",
            0x50 => "ArrowDown",
            0x51 => "PageDown",
            0x52 => "Insert",
            0x53 => "Delete",
            0x5B => "MetaLeft",
            0x5C => "MetaRight",
            0x5D => "ContextMenu",
            _ => null,
        };
    }
}
