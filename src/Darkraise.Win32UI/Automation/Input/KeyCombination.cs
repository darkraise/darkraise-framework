using System.Text;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>A key pressed with modifier keys held, such as <c>Ctrl+Alt+S</c>.</summary>
/// <param name="Modifiers">The modifier keys held.</param>
/// <param name="Key">The key pressed; never a modifier key itself.</param>
public readonly record struct KeyCombination(ModifierKeys Modifiers, KeyCode Key)
{
    /// <summary>
    /// Reads text such as <c>Ctrl+Alt+S</c>: tokens split on <c>+</c> and trimmed, every token but the last a modifier
    /// (<c>Ctrl</c> or <c>Control</c>, <c>Shift</c>, <c>Alt</c>, <c>Win</c>, any case, each at most once), the last a
    /// key name as <see cref="Keyboard.Send(string, CancellationToken)"/> reads it that is not itself a modifier key.
    /// </summary>
    /// <param name="text">The text to read.</param>
    /// <param name="combination">The combination read, or <c>default</c> when the text is refused.</param>
    /// <returns>Whether the text names exactly one key with modifiers.</returns>
    public static bool TryParse(string? text, out KeyCombination combination)
    {
        combination = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var tokens = text.Split('+');
        var modifiers = ModifierKeys.None;
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            var modifier = ModifierOf(tokens[i].Trim());
            if (modifier == ModifierKeys.None || (modifiers & modifier) != 0)
                return false;
            modifiers |= modifier;
        }

        if (!TryParseKey(tokens[^1].Trim(), out var key))
            return false;

        combination = new KeyCombination(modifiers, key);
        return true;
    }

    /// <summary>Writes the modifiers in the order Ctrl, Shift, Alt, Win, then the key (<c>0</c>–<c>9</c> for the digit keys).</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        if ((Modifiers & ModifierKeys.Ctrl) != 0)
            text.Append("Ctrl+");
        if ((Modifiers & ModifierKeys.Shift) != 0)
            text.Append("Shift+");
        if ((Modifiers & ModifierKeys.Alt) != 0)
            text.Append("Alt+");
        if ((Modifiers & ModifierKeys.Win) != 0)
            text.Append("Win+");
        if (Key is >= KeyCode.D0 and <= KeyCode.D9)
            text.Append((char)Key);
        else
            text.Append(Key.ToString());
        return text.ToString();
    }

    static ModifierKeys ModifierOf(string token)
    {
        if (
            token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
            || token.Equals("Control", StringComparison.OrdinalIgnoreCase)
        )
            return ModifierKeys.Ctrl;
        if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            return ModifierKeys.Shift;
        if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            return ModifierKeys.Alt;
        if (token.Equals("Win", StringComparison.OrdinalIgnoreCase))
            return ModifierKeys.Win;
        return ModifierKeys.None;
    }

    static bool TryParseKey(string name, out KeyCode key)
    {
        key = KeyCode.None;
        // ParseKeyName falls back to Enum.TryParse, which would read "65" as the raw code of A.
        if (name.Length == 0 || (name.Length > 1 && name.All(char.IsAsciiDigit)))
            return false;
        try
        {
            key = Keyboard.ParseKeyName(name);
        }
        catch (ArgumentException)
        {
            return false;
        }
        return key != KeyCode.None && Enum.IsDefined(key) && !IsModifierKey(key);
    }

    static bool IsModifierKey(KeyCode key) =>
        key
            is KeyCode.Shift
                or KeyCode.Control
                or KeyCode.Alt
                or KeyCode.LWin
                or KeyCode.RWin
                or KeyCode.LShift
                or KeyCode.RShift
                or KeyCode.LControl
                or KeyCode.RControl
                or KeyCode.LAlt
                or KeyCode.RAlt;
}
