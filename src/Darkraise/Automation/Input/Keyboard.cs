using System.Runtime.InteropServices;
using Darkraise.Automation.Interop;

namespace Darkraise.Automation.Input;

/// <summary>
/// Static class for keyboard operations.
/// </summary>
public static class Keyboard
{
    static readonly Dictionary<string, KeyCode> _keyNames = BuildKeyNameMap();

    /// <summary>
    /// Sends a key combination string.
    /// Format: "Ctrl+A", "Alt+F4", "Tab", "Shift+Enter", "A", "Hello" (as individual keys).
    /// Use "!" prefix for text mode: "!Hello World" sends as text.
    /// The "+" key itself can be sent as "Ctrl+OemPlus", "Shift+OemPlus", or "OemPlus".
    /// A trailing "+" after modifiers sends the "+" key: "Ctrl++" sends Ctrl+OemPlus.
    /// </summary>
    public static void Send(string keys)
    {
        if (string.IsNullOrEmpty(keys))
            return;

        if (keys.StartsWith('!'))
        {
            SendText(keys[1..]);
            return;
        }

        var modifiers = ModifierKeys.None;
        KeyCode? mainKey = null;

        // Parse modifiers from the front, leaving the remainder as the main key.
        // This handles "Ctrl+Shift+A", "Ctrl++", "Alt+F4", "+", etc.
        var remaining = keys.AsSpan();
        while (remaining.Length > 0)
        {
            var plusIdx = remaining.IndexOf('+');
            if (plusIdx < 0)
            {
                // No more '+', remainder is the main key
                mainKey = ParseKeyName(remaining.Trim().ToString());
                break;
            }

            if (plusIdx == 0)
            {
                // Leading or consecutive '+' — the key itself is '+'
                mainKey = KeyCode.OemPlus;
                break;
            }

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
                // Not a modifier — this is the main key (rest after '+' is ignored)
                mainKey = ParseKeyName(part.ToString());
                break;
            }

            remaining = remaining[(plusIdx + 1)..];

            // If nothing remains after the last '+', the key is '+' itself
            if (remaining.Length == 0)
            {
                mainKey = KeyCode.OemPlus;
                break;
            }
        }

        if (mainKey.HasValue)
            SendKeyCombo(modifiers, mainKey.Value);
    }

    /// <summary>
    /// Sends multiple key combination strings in sequence, calling <see cref="Send(string)"/> for each.
    /// </summary>
    /// <param name="keys">One or more key strings (e.g. "Ctrl+A", "Ctrl+C").</param>
    public static void Send(params string[] keys)
    {
        foreach (var k in keys)
            Send(k);
    }

    /// <summary>
    /// Sends a rich key-sequence expression supporting space-separated combos, brace-enclosed
    /// named keys with optional repeat counts, and double-quoted literal text.
    /// <para>Supported token forms:</para>
    /// <list type="bullet">
    ///   <item><description>Bare combo token: <c>Ctrl+A</c>, <c>Alt+F4</c>, <c>Enter</c></description></item>
    ///   <item><description>Brace key: <c>{Enter}</c>, <c>{Tab}</c>, <c>{Delete}</c></description></item>
    ///   <item><description>Brace key with repeat: <c>{Enter 3}</c>, <c>{Space 5}</c></description></item>
    ///   <item><description>Quoted literal text: <c>"Hello World"</c></description></item>
    ///   <item><description>Mixed: <c>Ctrl+A {Delete 3} "replacement" Enter</c></description></item>
    /// </list>
    /// </summary>
    /// <param name="expression">The key-sequence expression to evaluate and send.</param>
    public static void SendKeys(string expression)
    {
        if (string.IsNullOrEmpty(expression))
            return;

        var pos = 0;
        var len = expression.Length;

        while (pos < len)
        {
            var ch = expression[pos];

            // Skip whitespace between tokens
            if (char.IsWhiteSpace(ch))
            {
                pos++;
                continue;
            }

            // Quoted literal text: "Hello World"
            if (ch == '"')
            {
                pos++; // skip opening quote
                var start = pos;
                while (pos < len && expression[pos] != '"')
                {
                    // Support \" escape inside quoted strings
                    if (expression[pos] == '\\' && pos + 1 < len && expression[pos + 1] == '"')
                        pos++; // skip backslash, the '"' will be included on next iteration advance
                    pos++;
                }
                // Unescape \" sequences in the captured text
                var text = expression[start..pos].Replace("\\\"", "\"");
                if (pos < len)
                    pos++; // skip closing quote
                SendText(text);
                continue;
            }

            // Brace-enclosed key (possibly with repeat): {Enter}, {Tab 3}
            if (ch == '{')
            {
                pos++; // skip '{'
                var start = pos;
                while (pos < len && expression[pos] != '}')
                    pos++;

                var inner = expression[start..pos].Trim();
                if (pos < len)
                    pos++; // skip '}'

                // Check for repeat count: "Enter 3"
                var spaceIdx = inner.IndexOf(' ');
                string keyName;
                int repeat;
                if (spaceIdx > 0)
                {
                    keyName = inner[..spaceIdx].Trim();
                    var countStr = inner[(spaceIdx + 1)..].Trim();
                    repeat = int.TryParse(countStr, out var n) && n > 0 ? n : 1;
                }
                else
                {
                    keyName = inner;
                    repeat = 1;
                }

                if (!string.IsNullOrEmpty(keyName))
                {
                    var keyCode = ParseKeyName(keyName);
                    for (var i = 0; i < repeat; i++)
                        Press(keyCode);
                }
                continue;
            }

            // Bare combo token: everything up to the next space, '{', or '"'
            {
                var start = pos;
                while (pos < len && !char.IsWhiteSpace(expression[pos]) && expression[pos] != '{' && expression[pos] != '"')
                    pos++;

                var token = expression[start..pos];
                if (!string.IsNullOrEmpty(token))
                    Send(token);
            }
        }
    }

    /// <summary>
    /// Sends text string using the configured method.
    /// </summary>
    public static void SendText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var opts = AutomationSettings.Keyboard;

        switch (opts.TextSendMethod)
        {
            case TextSendMethod.Paste:
                Clipboard.Paste(text);
                break;
            case TextSendMethod.WmChar:
                SendTextViaWmChar(text);
                break;
            default:
                SendTextViaSendInput(text, opts.TextSpeed);
                break;
        }
    }

    /// <summary>Sends a key down event.</summary>
    public static void KeyDown(KeyCode key) => SendKey(key, false);

    /// <summary>Sends a key up event.</summary>
    public static void KeyUp(KeyCode key) => SendKey(key, true);

    /// <summary>Presses and releases a key.</summary>
    public static void Press(KeyCode key)
    {
        SendKey(key, false);
        var speed = AutomationSettings.Keyboard.KeySpeed;
        if (speed > 0)
            Thread.Sleep(speed);
        SendKey(key, true);
    }

    /// <summary>Checks if a key is currently pressed.</summary>
    public static bool IsPressed(KeyCode key) => (NativeMethods.GetAsyncKeyState((int)key) & 0x8000) != 0;

    /// <summary>Checks if a toggle key (CapsLock, NumLock, ScrollLock) is toggled on.</summary>
    public static bool IsToggled(KeyCode key) => (NativeMethods.GetKeyState((int)key) & 0x0001) != 0;

    /// <summary>Waits for a key to be pressed.</summary>
    public static bool WaitForKey(double timeoutSeconds, KeyCode key, CancellationToken cancellationToken = default) =>
        AutomationWait.WaitFor(timeoutSeconds, () => IsPressed(key), cancellationToken);

    /// <summary>Sends a key combination with modifiers.</summary>
    public static void SendKeyCombo(ModifierKeys modifiers, KeyCode key)
    {
        var speed = AutomationSettings.Keyboard.KeySpeed;

        if ((modifiers & ModifierKeys.Ctrl) != 0)
            SendKey(KeyCode.Control, false);
        if ((modifiers & ModifierKeys.Shift) != 0)
            SendKey(KeyCode.Shift, false);
        if ((modifiers & ModifierKeys.Alt) != 0)
            SendKey(KeyCode.Alt, false);
        if ((modifiers & ModifierKeys.Win) != 0)
            SendKey(KeyCode.LWin, false);

        SendKey(key, false);
        if (speed > 0)
            Thread.Sleep(speed);
        SendKey(key, true);

        if ((modifiers & ModifierKeys.Win) != 0)
            SendKey(KeyCode.LWin, true);
        if ((modifiers & ModifierKeys.Alt) != 0)
            SendKey(KeyCode.Alt, true);
        if ((modifiers & ModifierKeys.Shift) != 0)
            SendKey(KeyCode.Shift, true);
        if ((modifiers & ModifierKeys.Ctrl) != 0)
            SendKey(KeyCode.Control, true);

        if (speed > 0)
            Thread.Sleep(speed);
    }

    static void SendKey(KeyCode key, bool keyUp)
    {
        uint flags = keyUp ? NativeConstants.KEYEVENTF_KEYUP : 0;

        // Extended keys need the extended flag
        if (IsExtendedKey(key))
            flags |= NativeConstants.KEYEVENTF_EXTENDEDKEY;

        var scan = NativeMethods.MapVirtualKeyW((uint)key, 0);

        var input = new INPUT
        {
            Type = NativeConstants.INPUT_KEYBOARD,
            Union = new INPUTUNION
            {
                Keyboard = new KEYBDINPUT
                {
                    Vk = (ushort)key,
                    Scan = (ushort)scan,
                    Flags = flags,
                },
            },
        };
        NativeMethods.SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    static void SendTextViaSendInput(string text, int charDelay)
    {
        Span<char> surrogateBuffer = stackalloc char[2];
        foreach (var rune in text.EnumerateRunes())
        {
            INPUT[] inputs;
            if (rune.IsBmp)
            {
                var ch = (char)rune.Value;
                inputs =
                [
                    new()
                    {
                        Type = NativeConstants.INPUT_KEYBOARD,
                        Union = new INPUTUNION
                        {
                            Keyboard = new KEYBDINPUT { Scan = ch, Flags = NativeConstants.KEYEVENTF_UNICODE },
                        },
                    },
                    new()
                    {
                        Type = NativeConstants.INPUT_KEYBOARD,
                        Union = new INPUTUNION
                        {
                            Keyboard = new KEYBDINPUT
                            {
                                Scan = ch,
                                Flags = NativeConstants.KEYEVENTF_UNICODE | NativeConstants.KEYEVENTF_KEYUP,
                            },
                        },
                    },
                ];
            }
            else
            {
                rune.EncodeToUtf16(surrogateBuffer);
                var chars = surrogateBuffer;
                inputs =
                [
                    new()
                    {
                        Type = NativeConstants.INPUT_KEYBOARD,
                        Union = new INPUTUNION
                        {
                            Keyboard = new KEYBDINPUT { Scan = chars[0], Flags = NativeConstants.KEYEVENTF_UNICODE },
                        },
                    },
                    new()
                    {
                        Type = NativeConstants.INPUT_KEYBOARD,
                        Union = new INPUTUNION
                        {
                            Keyboard = new KEYBDINPUT { Scan = chars[1], Flags = NativeConstants.KEYEVENTF_UNICODE },
                        },
                    },
                    new()
                    {
                        Type = NativeConstants.INPUT_KEYBOARD,
                        Union = new INPUTUNION
                        {
                            Keyboard = new KEYBDINPUT
                            {
                                Scan = chars[1],
                                Flags = NativeConstants.KEYEVENTF_UNICODE | NativeConstants.KEYEVENTF_KEYUP,
                            },
                        },
                    },
                    new()
                    {
                        Type = NativeConstants.INPUT_KEYBOARD,
                        Union = new INPUTUNION
                        {
                            Keyboard = new KEYBDINPUT
                            {
                                Scan = chars[0],
                                Flags = NativeConstants.KEYEVENTF_UNICODE | NativeConstants.KEYEVENTF_KEYUP,
                            },
                        },
                    },
                ];
            }
            NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
            if (charDelay > 0)
                Thread.Sleep(charDelay);
        }
    }

    static void SendTextViaWmChar(string text)
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        var guiInfo = new GUITHREADINFO { CbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        var threadId = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
        if (NativeMethods.GetGUIThreadInfo(threadId, ref guiInfo) && guiInfo.HwndFocus != 0)
            hwnd = guiInfo.HwndFocus;

        foreach (var ch in text)
            NativeMethods.PostMessageW(hwnd, NativeConstants.WM_CHAR, ch, 0);
    }

    static bool IsExtendedKey(KeyCode key) =>
        key
            is KeyCode.Insert
                or KeyCode.Delete
                or KeyCode.Home
                or KeyCode.End
                or KeyCode.PageUp
                or KeyCode.PageDown
                or KeyCode.Left
                or KeyCode.Right
                or KeyCode.Up
                or KeyCode.Down
                or KeyCode.NumLock
                or KeyCode.PrintScreen
                or KeyCode.Divide
                or KeyCode.RControl
                or KeyCode.RAlt
                or KeyCode.RWin
                or KeyCode.Apps;

    internal static KeyCode ParseKeyName(string name)
    {
        if (_keyNames.TryGetValue(name.ToLowerInvariant(), out var key))
            return key;

        if (name.Length == 1)
        {
            var ch = char.ToUpperInvariant(name[0]);
            if (ch is >= 'A' and <= 'Z')
                return (KeyCode)ch;
            if (ch is >= '0' and <= '9')
                return (KeyCode)ch;
        }

        if (Enum.TryParse<KeyCode>(name, true, out var parsed))
            return parsed;

        throw new ArgumentException($"Unknown key name: '{name}'");
    }

    static Dictionary<string, KeyCode> BuildKeyNameMap() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["enter"] = KeyCode.Enter,
            ["return"] = KeyCode.Enter,
            ["tab"] = KeyCode.Tab,
            ["escape"] = KeyCode.Escape,
            ["esc"] = KeyCode.Escape,
            ["space"] = KeyCode.Space,
            ["backspace"] = KeyCode.Back,
            ["back"] = KeyCode.Back,
            ["delete"] = KeyCode.Delete,
            ["del"] = KeyCode.Delete,
            ["insert"] = KeyCode.Insert,
            ["ins"] = KeyCode.Insert,
            ["home"] = KeyCode.Home,
            ["end"] = KeyCode.End,
            ["pageup"] = KeyCode.PageUp,
            ["pgup"] = KeyCode.PageUp,
            ["pagedown"] = KeyCode.PageDown,
            ["pgdn"] = KeyCode.PageDown,
            ["left"] = KeyCode.Left,
            ["right"] = KeyCode.Right,
            ["up"] = KeyCode.Up,
            ["down"] = KeyCode.Down,
            ["capslock"] = KeyCode.CapsLock,
            ["numlock"] = KeyCode.NumLock,
            ["scrolllock"] = KeyCode.ScrollLock,
            ["printscreen"] = KeyCode.PrintScreen,
            ["prtsc"] = KeyCode.PrintScreen,
            ["pause"] = KeyCode.Pause,
            ["f1"] = KeyCode.F1,
            ["f2"] = KeyCode.F2,
            ["f3"] = KeyCode.F3,
            ["f4"] = KeyCode.F4,
            ["f5"] = KeyCode.F5,
            ["f6"] = KeyCode.F6,
            ["f7"] = KeyCode.F7,
            ["f8"] = KeyCode.F8,
            ["f9"] = KeyCode.F9,
            ["f10"] = KeyCode.F10,
            ["f11"] = KeyCode.F11,
            ["f12"] = KeyCode.F12,
            ["apps"] = KeyCode.Apps,
            ["menu"] = KeyCode.Apps,
        };
}
