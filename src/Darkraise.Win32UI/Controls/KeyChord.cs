namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>
/// A key press together with its modifier state, delivered by
/// <see cref="Window.PreviewKeyDown"/> so apps can implement global shortcuts
/// (e.g. Ctrl+Shift+P) without P/Invoking the modifier state themselves.
/// <see cref="KeyCode"/> is the Win32 virtual-key code.
/// <para>
/// The text form is the storage form: <see cref="Format"/> writes what
/// <see cref="TryParse(string?, out KeyChord)"/> reads back, so a keymap can be persisted and
/// restored without a second spelling of the same chord. Parsing is STRICT — a chord that is not
/// exactly one key with each modifier named at most once is refused rather than interpreted, so a
/// typo in a settings file cannot quietly become a different shortcut.
/// </para>
/// </summary>
public readonly record struct KeyChord(int KeyCode, bool Ctrl, bool Shift, bool Alt)
{
    /// <summary>
    /// Parse a "Ctrl+Shift+P"-style chord into a virtual-key code plus modifier flags.
    /// Tokens are '+'-separated, case- and whitespace-insensitive; modifiers are Ctrl/Control,
    /// Shift and Alt, and exactly one token names the key. Feeds the app shortcut map
    /// (FR-UI-03/11).
    /// </summary>
    /// <exception cref="ArgumentException">The string is null, empty, or whitespace.</exception>
    /// <exception cref="FormatException">No key token, more than one, a repeated modifier, or an
    /// unrecognized key.</exception>
    public static KeyChord Parse(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return TryParseCore(text, out var chord, out string? error) ? chord : throw new FormatException(error);
    }

    /// <summary>
    /// The non-throwing form, for text that came from a settings file or a user. False leaves
    /// <paramref name="chord"/> at its default; nothing is guessed and nothing is repaired.
    /// </summary>
    public static bool TryParse(string? text, out KeyChord chord)
    {
        chord = default;
        return !string.IsNullOrWhiteSpace(text) && TryParseCore(text, out chord, out _);
    }

    /// <summary>
    /// The canonical text for this chord: modifiers in the fixed order Ctrl, Shift, Alt, then the
    /// key. A key with no name is written as its virtual-key escape, so every chord the platform can
    /// deliver has a spelling and <see cref="TryParse(string?, out KeyChord)"/> reads all of them
    /// back.
    /// </summary>
    public string Format()
    {
        var text = new System.Text.StringBuilder();
        if (Ctrl)
            text.Append("Ctrl+");
        if (Shift)
            text.Append("Shift+");
        if (Alt)
            text.Append("Alt+");
        return text.Append(KeyName(KeyCode)).ToString();
    }

    /// <summary>The lowest and highest virtual-key codes a chord may carry. 0 is "no key" and 255 is
    /// the reserved VK__none_; an escape naming either is a typo, not a key.</summary>
    private const int MinKey = 1;
    private const int MaxKey = 254;

    /// <summary>The prefix of the virtual-key escape, for keys the tables below do not name.</summary>
    private const string EscapePrefix = "VK";

    private static bool TryParseCore(string text, out KeyChord chord, out string? error)
    {
        chord = default;
        bool ctrl = false,
            shift = false,
            alt = false,
            plus = false;
        string? keyToken = null;

        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (raw.Length == 0)
            {
                // An empty token is the separator standing in for the '+' KEY: "Ctrl++" splits to
                // three tokens, the last two of which are this. It names the same key however many
                // times it appears, so it is recorded once and checked against a real key token.
                plus = true;
                continue;
            }

            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    if (ctrl)
                    {
                        error = $"Shortcut '{text}' names Ctrl twice.";
                        return false;
                    }
                    ctrl = true;
                    continue;
                case "shift":
                    if (shift)
                    {
                        error = $"Shortcut '{text}' names Shift twice.";
                        return false;
                    }
                    shift = true;
                    continue;
                case "alt":
                    if (alt)
                    {
                        error = $"Shortcut '{text}' names Alt twice.";
                        return false;
                    }
                    alt = true;
                    continue;
            }

            if (keyToken is not null)
            {
                error = $"Shortcut '{text}' names more than one key.";
                return false;
            }

            keyToken = raw;
        }

        if (plus)
        {
            if (keyToken is not null)
            {
                error = $"Shortcut '{text}' names more than one key.";
                return false;
            }

            keyToken = "+";
        }

        if (keyToken is null)
        {
            error = $"Shortcut '{text}' has no key, only modifiers.";
            return false;
        }

        if (TryParseKey(keyToken) is not { } key)
        {
            error = $"Unknown key '{keyToken}'.";
            return false;
        }

        chord = new KeyChord(key, ctrl, shift, alt);
        error = null;
        return true;
    }

    private static int? TryParseKey(string token)
    {
        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
                return c; // VK_A..VK_Z == 'A'..'Z', VK_0..VK_9 == '0'..'9'
            return Punctuation.TryGetValue(c, out int vk) ? vk : null;
        }

        string k = token.ToLowerInvariant();

        // The escape, for a key no table names: VK followed by the decimal virtual-key code. Range
        // checked, because a code outside it is a typo rather than a key nobody has heard of.
        if (k.StartsWith("vk", StringComparison.Ordinal))
        {
            return int.TryParse(k.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int escaped) && escaped is >= MinKey and <= MaxKey
                ? escaped
                : null;
        }

        if (k[0] == 'f' && int.TryParse(k.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int fn) && fn is >= 1 and <= 24)
            return 0x6F + fn; // VK_F1 (0x70)..VK_F24 (0x87)

        return Named.TryGetValue(k, out int named) ? named : null;
    }

    /// <summary>
    /// The name this chord's key is written with. A letter, digit or named key uses its own name; a
    /// key only the punctuation table knows uses its character; anything else takes the escape.
    /// </summary>
    private static string KeyName(int keyCode)
    {
        if (keyCode is >= 'A' and <= 'Z' or >= '0' and <= '9')
            return ((char)keyCode).ToString();
        if (keyCode is >= 0x70 and <= 0x87)
            return "F" + (keyCode - 0x6F).ToString(CultureInfo.InvariantCulture);
        foreach (var (name, vk) in NamedOrder)
        {
            if (vk == keyCode)
                return name;
        }

        foreach (var (character, vk) in PunctuationOrder)
        {
            if (vk == keyCode)
                return character.ToString();
        }

        return EscapePrefix + keyCode.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The punctuation keys, in the order <see cref="KeyName"/> searches for a code. Like
    /// <see cref="NamedOrder"/>, the first spelling of a code is the one it is written back as, so
    /// the aliases follow the canonical character — <c>'='</c> shares VK_OEM_PLUS with <c>'+'</c>,
    /// and a chord holding that code must round-trip to <c>+</c> every run rather than to whichever
    /// spelling a dictionary happened to enumerate first.
    /// </summary>
    private static readonly (char Character, int Key)[] PunctuationOrder =
    [
        ('+', 0xBB), // VK_OEM_PLUS
        ('-', 0xBD), // VK_OEM_MINUS
        ('[', 0xDB), // VK_OEM_4
        (']', 0xDD), // VK_OEM_6
        ('\\', 0xDC), // VK_OEM_5
        (',', 0xBC), // VK_OEM_COMMA
        ('.', 0xBE), // VK_OEM_PERIOD
        (';', 0xBA), // VK_OEM_1
        ('\'', 0xDE), // VK_OEM_7
        // The line-comment key. Its absence made Ctrl+/ — which the editor has bound since P8 — the
        // one shipped shortcut that could not be written down.
        ('/', 0xBF), // VK_OEM_2
        ('`', 0xC0), // VK_OEM_3
        ('=', 0xBB), // the same key as '+', spelled the way an unshifted keyboard prints it
    ];

    private static readonly Dictionary<char, int> Punctuation = PunctuationOrder.ToDictionary(
        entry => entry.Character,
        entry => entry.Key
    );

    /// <summary>
    /// The named keys, in the order <see cref="KeyName"/> searches for a code. The first spelling of
    /// a code is the one it is written back as, so the aliases follow the canonical name.
    /// </summary>
    private static readonly (string Name, int Key)[] NamedOrder =
    [
        ("Space", 0x20),
        ("Enter", 0x0D),
        ("Return", 0x0D),
        ("Esc", 0x1B),
        ("Escape", 0x1B),
        ("Tab", 0x09),
        ("Backspace", 0x08),
        ("Back", 0x08),
        ("Delete", 0x2E),
        ("Del", 0x2E),
        ("Insert", 0x2D),
        ("Ins", 0x2D),
        ("Home", 0x24),
        ("End", 0x23),
        ("PageUp", 0x21),
        ("PgUp", 0x21),
        ("PageDown", 0x22),
        ("PgDn", 0x22),
        ("Left", 0x25),
        ("Up", 0x26),
        ("Right", 0x27),
        ("Down", 0x28),
        // The numeric keypad. Separate virtual keys from the digit row and from the OEM punctuation,
        // so a keymap that binds Ctrl+NumpadAdd is not the same binding as Ctrl++.
        ("Numpad0", 0x60),
        ("Numpad1", 0x61),
        ("Numpad2", 0x62),
        ("Numpad3", 0x63),
        ("Numpad4", 0x64),
        ("Numpad5", 0x65),
        ("Numpad6", 0x66),
        ("Numpad7", 0x67),
        ("Numpad8", 0x68),
        ("Numpad9", 0x69),
        ("NumpadMultiply", 0x6A),
        ("NumpadAdd", 0x6B),
        ("NumpadSubtract", 0x6D),
        ("NumpadDecimal", 0x6E),
        ("NumpadDivide", 0x6F),
    ];

    private static readonly Dictionary<string, int> Named = BuildNamed();

    private static Dictionary<string, int> BuildNamed()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, key) in NamedOrder)
            map[name.ToLowerInvariant()] = key;
        return map;
    }
}
