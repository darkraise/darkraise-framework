namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A key press together with its modifier state, delivered by
/// <see cref="Window.PreviewKeyDown"/> so apps can implement global shortcuts
/// (e.g. Ctrl+Shift+P) without P/Invoking the modifier state themselves.
/// <see cref="KeyCode"/> is the Win32 virtual-key code.
/// </summary>
public readonly record struct KeyChord(int KeyCode, bool Ctrl, bool Shift, bool Alt)
{
    /// <summary>
    /// Parse a "Ctrl+Shift+P"-style chord into a virtual-key code plus modifier flags.
    /// Tokens are '+'-separated, case- and whitespace-insensitive; every token but the
    /// last is a modifier (Ctrl/Control, Shift, Alt) and the last is the key. Feeds the
    /// app shortcut map (FR-UI-03/11).
    /// </summary>
    /// <exception cref="ArgumentException">The string is null, empty, or whitespace.</exception>
    /// <exception cref="FormatException">No key token, or the key token is unrecognized.</exception>
    public static KeyChord Parse(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        bool ctrl = false,
            shift = false,
            alt = false;
        string? keyToken = null;

        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (raw.Length == 0)
            {
                keyToken = "+"; // e.g. "Ctrl++" or a trailing '+' means the plus key itself
                continue;
            }
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    ctrl = true;
                    break;
                case "shift":
                    shift = true;
                    break;
                case "alt":
                    alt = true;
                    break;
                default:
                    keyToken = raw;
                    break;
            }
        }

        if (keyToken is null)
            throw new FormatException($"Shortcut '{text}' has no key, only modifiers.");

        return new KeyChord(ParseKey(keyToken), ctrl, shift, alt);
    }

    private static int ParseKey(string token)
    {
        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
                return c; // VK_A..VK_Z == 'A'..'Z'
            if (c is >= '0' and <= '9')
                return c; // VK_0..VK_9 == '0'..'9'
            return c switch
            {
                '+' => 0xBB, // VK_OEM_PLUS
                '-' => 0xBD, // VK_OEM_MINUS
                '[' => 0xDB, // VK_OEM_4
                ']' => 0xDD, // VK_OEM_6
                '\\' => 0xDC, // VK_OEM_5
                ',' => 0xBC, // VK_OEM_COMMA
                '.' => 0xBE, // VK_OEM_PERIOD
                ';' => 0xBA, // VK_OEM_1
                '\'' => 0xDE, // VK_OEM_7
                _ => throw new FormatException($"Unknown key '{token}'."),
            };
        }

        string k = token.ToLowerInvariant();
        if (k[0] == 'f' && int.TryParse(k.AsSpan(1), out int fn) && fn is >= 1 and <= 24)
            return 0x6F + fn; // VK_F1 (0x70)..VK_F24 (0x87)

        return k switch
        {
            "space" => 0x20,
            "enter" or "return" => 0x0D,
            "esc" or "escape" => 0x1B,
            "tab" => 0x09,
            "backspace" or "back" => 0x08,
            "delete" or "del" => 0x2E,
            "insert" or "ins" => 0x2D,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" or "pgup" => 0x21,
            "pagedown" or "pgdn" => 0x22,
            "left" => 0x25,
            "up" => 0x26,
            "right" => 0x27,
            "down" => 0x28,
            _ => throw new FormatException($"Unknown key '{token}'."),
        };
    }
}
