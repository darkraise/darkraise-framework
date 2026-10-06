// src/Darkraise.Imaging.Editor/Input/KeyChordText.cs
using System.Globalization;
using System.Text;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Input;

/// <summary>
/// Inverse of <see cref="KeyChord.Parse"/>, which the framework ships without: KeyChord is a record struct
/// with no ToString override, so its generated one prints field names. Every string produced here must
/// parse back to the same chord — pinned by round-trip test.
/// </summary>
public static class KeyChordText
{
    public static string Format(KeyChord chord)
    {
        var text = new StringBuilder();
        if (chord.Ctrl)
            text.Append("Ctrl+");
        if (chord.Shift)
            text.Append("Shift+");
        if (chord.Alt)
            text.Append("Alt+");
        return text.Append(FormatKey(chord.KeyCode)).ToString();
    }

    private static string FormatKey(int keyCode)
    {
        if (keyCode is >= 'A' and <= 'Z' or >= '0' and <= '9')
            return ((char)keyCode).ToString();
        if (keyCode is >= 0x70 and <= 0x87)
            return "F" + (keyCode - 0x6F).ToString(CultureInfo.InvariantCulture);

        return keyCode switch
        {
            0xBB => "+", // VK_OEM_PLUS
            0xBD => "-", // VK_OEM_MINUS
            0xDB => "[", // VK_OEM_4
            0xDD => "]", // VK_OEM_6
            0xDC => "\\", // VK_OEM_5
            0xBC => ",", // VK_OEM_COMMA
            0xBE => ".", // VK_OEM_PERIOD
            0xBA => ";", // VK_OEM_1
            0xDE => "'", // VK_OEM_7
            0x20 => "Space",
            0x0D => "Enter",
            0x1B => "Esc",
            0x09 => "Tab",
            0x08 => "Backspace",
            0x2E => "Delete",
            0x2D => "Insert",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            // A chord captured from a key the grammar does not name still needs a printable hint rather
            // than an exception in the middle of building a menu.
            _ => "VK_" + keyCode.ToString("X2", CultureInfo.InvariantCulture),
        };
    }
}
