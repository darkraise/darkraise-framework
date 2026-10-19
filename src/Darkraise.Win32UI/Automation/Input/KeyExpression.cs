namespace Darkraise.Win32UI.Automation.Input;

/// <summary>One step of a parsed key expression.</summary>
internal abstract record KeyAction;

/// <summary>A key pressed while the given modifiers are held.</summary>
internal sealed record KeyComboAction(ModifierKeys Modifiers, KeyCode Key) : KeyAction;

/// <summary>A key pressed <see cref="Count"/> times.</summary>
internal sealed record KeyPressAction(KeyCode Key, int Count) : KeyAction;

/// <summary>Literal text typed as characters.</summary>
internal sealed record KeyTextAction(string Text) : KeyAction;

/// <summary>
/// Parses the key formats of <c>Keyboard.Send(string)</c> and <c>Keyboard.SendKeys</c> without sending
/// anything, so a bad expression can fail before any key reaches the target.
/// </summary>
internal static class KeyExpression
{
    /// <summary>The largest repeat count a brace key such as <c>{Enter 3}</c> accepts.</summary>
    internal const int MaxRepeat = 1000;

    /// <summary>Parses the <c>Keyboard.Send(string)</c> format. Returns null for an empty string.</summary>
    public static KeyAction? ParseCombo(string keys)
    {
        if (string.IsNullOrEmpty(keys))
            return null;

        if (keys.StartsWith('!'))
            return new KeyTextAction(keys[1..]);

        var modifiers = ModifierKeys.None;
        var remaining = keys.AsSpan();
        while (remaining.Length > 0)
        {
            var plusIdx = remaining.IndexOf('+');
            if (plusIdx < 0)
                return new KeyComboAction(modifiers, Keyboard.ParseKeyName(remaining.Trim().ToString()));

            // A leading or doubled '+' is the '+' key itself.
            if (plusIdx == 0)
                return new KeyComboAction(modifiers, KeyCode.OemPlus);

            var part = remaining[..plusIdx].Trim();
            if (
                part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
                || part.Equals("Control", StringComparison.OrdinalIgnoreCase)
            )
            {
                modifiers |= ModifierKeys.Ctrl;
            }
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Shift;
            }
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Alt;
            }
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Win;
            }
            else
            {
                // Not a modifier: this is the main key and the rest after '+' is ignored.
                return new KeyComboAction(modifiers, Keyboard.ParseKeyName(part.ToString()));
            }

            remaining = remaining[(plusIdx + 1)..];
        }

        // Modifiers followed by a trailing '+': the key is '+' itself.
        return new KeyComboAction(modifiers, KeyCode.OemPlus);
    }

    /// <summary>Parses the <c>Keyboard.SendKeys</c> format into the actions to perform, in order.</summary>
    public static IReadOnlyList<KeyAction> ParseSequence(string expression)
    {
        var actions = new List<KeyAction>();
        if (string.IsNullOrEmpty(expression))
            return actions;

        var pos = 0;
        var len = expression.Length;

        while (pos < len)
        {
            var ch = expression[pos];

            if (char.IsWhiteSpace(ch))
            {
                pos++;
                continue;
            }

            if (ch == '"')
            {
                pos++;
                var start = pos;
                while (pos < len && expression[pos] != '"')
                {
                    if (expression[pos] == '\\' && pos + 1 < len && expression[pos + 1] == '"')
                        pos++;
                    pos++;
                }
                var text = expression[start..pos].Replace("\\\"", "\"");
                if (pos < len)
                    pos++;
                if (text.Length > 0)
                    actions.Add(new KeyTextAction(text));
                continue;
            }

            if (ch == '{')
            {
                pos++;
                var start = pos;
                while (pos < len && expression[pos] != '}')
                    pos++;

                var inner = expression[start..pos].Trim();
                if (pos < len)
                    pos++;

                var spaceIdx = inner.IndexOf(' ');
                string keyName;
                int repeat;
                if (spaceIdx > 0)
                {
                    keyName = inner[..spaceIdx].Trim();
                    var countStr = inner[(spaceIdx + 1)..].Trim();
                    // A run of digits too long for a long is still a count, just an absurd one.
                    var tooLarge = long.TryParse(countStr, out var n)
                        ? n > MaxRepeat
                        : countStr.Length > 0 && countStr.All(char.IsAsciiDigit);
                    if (tooLarge)
                        throw new ArgumentException($"Repeat count {countStr} for '{keyName}' exceeds {MaxRepeat}.");
                    repeat = n > 0 ? (int)n : 1;
                }
                else
                {
                    keyName = inner;
                    repeat = 1;
                }

                if (!string.IsNullOrEmpty(keyName))
                    actions.Add(new KeyPressAction(Keyboard.ParseKeyName(keyName), repeat));
                continue;
            }

            {
                var start = pos;
                while (pos < len && !char.IsWhiteSpace(expression[pos]) && expression[pos] != '{' && expression[pos] != '"')
                    pos++;

                var token = expression[start..pos];
                if (ParseCombo(token) is { } action)
                    actions.Add(action);
            }
        }

        return actions;
    }
}
