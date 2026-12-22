using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// Static class for keyboard operations.
/// </summary>
/// <remarks>
/// The sending methods take a <see cref="CancellationToken"/>. It is checked before every injected key event and
/// ends every key or character delay early; keys the call pressed are released before the
/// <see cref="OperationCanceledException"/> propagates.
/// <para>
/// While <see cref="AutomationSettings.ThrowOnBlockedInput"/> is set, they throw <see cref="InputBlockedException"/> when
/// Windows does not take their input. Every key the call pressed is still released, and a release that Windows does not
/// take never replaces an exception already on its way.
/// </para>
/// </remarks>
public static class Keyboard
{
    static readonly Dictionary<string, KeyCode> _keyNames = BuildKeyNameMap();

    static readonly KeyCode[] ReleasableModifiers =
    [
        KeyCode.LShift,
        KeyCode.RShift,
        KeyCode.LControl,
        KeyCode.RControl,
        KeyCode.LAlt,
        KeyCode.RAlt,
        KeyCode.LWin,
        KeyCode.RWin,
    ];

    static readonly (MouseButton Button, KeyCode Key)[] ReleasableButtons =
    [
        (MouseButton.Left, KeyCode.LButton),
        (MouseButton.Right, KeyCode.RButton),
        (MouseButton.Middle, KeyCode.MButton),
        (MouseButton.X1, KeyCode.XButton1),
        (MouseButton.X2, KeyCode.XButton2),
    ];

    /// <summary>
    /// Sends a key combination string.
    /// Format: "Ctrl+A", "Alt+F4", "Tab", "Shift+Enter", "A", "Hello" (as individual keys).
    /// Use "!" prefix for text mode: "!Hello World" sends as text.
    /// The "+" key itself can be sent as "Ctrl+OemPlus", "Shift+OemPlus", or "OemPlus".
    /// A trailing "+" after modifiers sends the "+" key: "Ctrl++" sends Ctrl+OemPlus.
    /// </summary>
    /// <param name="keys">The key combination to send.</param>
    /// <param name="cancellationToken">Stops sending between key events; keys already pressed are released.</param>
    /// <exception cref="ArgumentException">A key name is unknown. Nothing is sent.</exception>
    public static void Send(string keys, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (KeyExpression.ParseCombo(keys) is { } action)
            Execute(action, cancellationToken);
    }

    /// <summary>
    /// Sends multiple key combination strings in sequence, calling <see cref="Send(string, CancellationToken)"/> for each.
    /// </summary>
    /// <param name="keys">One or more key strings (e.g. "Ctrl+A", "Ctrl+C").</param>
    public static void Send(params string[] keys)
    {
        foreach (var k in keys)
            Send(k, CancellationToken.None);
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
    /// <param name="cancellationToken">Stops sending between key events; keys already pressed are released.</param>
    /// <exception cref="ArgumentException">
    /// A key name is unknown, or a repeat count exceeds 1000. The whole expression is parsed first, so nothing is sent.
    /// </exception>
    public static void SendKeys(string expression, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var action in KeyExpression.ParseSequence(expression))
            Execute(action, cancellationToken);
    }

    /// <summary>
    /// Sends text string using the configured method.
    /// </summary>
    /// <param name="text">The text to type.</param>
    /// <param name="cancellationToken">
    /// Stops typing between characters. With <see cref="TextSendMethod.Paste"/> the text is one paste, so the token is
    /// checked only before it.
    /// </param>
    public static void SendText(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(text))
            return;

        var opts = AutomationSettings.Keyboard;

        // Before the switch, so a refused Paste never writes the clipboard.
        InputSink.ThrowIfRefused();
        switch (opts.TextSendMethod)
        {
            case TextSendMethod.Paste:
                Clipboard.Paste(text);
                break;
            case TextSendMethod.WmChar:
                SendTextViaWmChar(text, cancellationToken);
                break;
            default:
                SendTextViaSendInput(text, opts.TextSpeed, cancellationToken);
                break;
        }
    }

    /// <summary>Sends a key down event.</summary>
    public static void KeyDown(KeyCode key) => SendKey(key, false);

    /// <summary>Sends a key up event.</summary>
    public static void KeyUp(KeyCode key) => SendKey(key, true);

    /// <summary>Presses and releases a key.</summary>
    /// <param name="key">The key to press.</param>
    /// <param name="cancellationToken">Ends the hold early; the key is released before the exception propagates.</param>
    public static void Press(KeyCode key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SendKey(key, false);
        InputBlockedException? blocked = null;
        try
        {
            Delay(AutomationSettings.Keyboard.KeySpeed, cancellationToken);
        }
        finally
        {
            blocked = TrySendKey(key, true);
        }
        InputSink.ThrowIfBlocked(blocked);
    }

    /// <summary>Checks if a key is currently pressed.</summary>
    public static bool IsPressed(KeyCode key) => (NativeMethods.GetAsyncKeyState((int)key) & 0x8000) != 0;

    /// <summary>Checks if a toggle key (CapsLock, NumLock, ScrollLock) is toggled on.</summary>
    public static bool IsToggled(KeyCode key) => (NativeMethods.GetKeyState((int)key) & 0x0001) != 0;

    /// <summary>Waits for a key to be pressed.</summary>
    public static bool WaitForKey(double timeoutSeconds, KeyCode key, CancellationToken cancellationToken = default) =>
        AutomationWait.WaitFor(timeoutSeconds, () => IsPressed(key), cancellationToken);

    /// <summary>Sends a key combination with modifiers.</summary>
    /// <param name="modifiers">The modifiers held while the key is pressed.</param>
    /// <param name="key">The key to press.</param>
    /// <param name="cancellationToken">
    /// Stops between key events; every key the call pressed is released, in reverse order, before the exception
    /// propagates.
    /// </param>
    public static void SendKeyCombo(ModifierKeys modifiers, KeyCode key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var speed = AutomationSettings.Keyboard.KeySpeed;
        var pressed = new KeyCode[5];
        var count = 0;
        InputBlockedException? blocked = null;

        try
        {
            if ((modifiers & ModifierKeys.Ctrl) != 0)
                PressDown(KeyCode.Control, pressed, ref count, cancellationToken);
            if ((modifiers & ModifierKeys.Shift) != 0)
                PressDown(KeyCode.Shift, pressed, ref count, cancellationToken);
            if ((modifiers & ModifierKeys.Alt) != 0)
                PressDown(KeyCode.Alt, pressed, ref count, cancellationToken);
            if ((modifiers & ModifierKeys.Win) != 0)
                PressDown(KeyCode.LWin, pressed, ref count, cancellationToken);

            PressDown(key, pressed, ref count, cancellationToken);
            Delay(speed, cancellationToken);
        }
        finally
        {
            while (count > 0)
            {
                var release = TrySendKey(pressed[--count], true);
                blocked ??= release;
            }
        }

        InputSink.ThrowIfBlocked(blocked);
        Delay(speed, cancellationToken);
    }

    /// <summary>
    /// Releases every modifier key and mouse button that is down, whoever pressed it. Call it after work that may
    /// have stopped between a press and its release, such as a cancelled or killed automation run.
    /// </summary>
    /// <returns>The number of release events sent.</returns>
    /// <exception cref="InputBlockedException">
    /// <see cref="AutomationSettings.ThrowOnBlockedInput"/> is set and Windows did not take a release. The others were
    /// sent all the same.
    /// </exception>
    public static int ReleaseAll()
    {
        var sink = InputSink.Current;
        var released = 0;
        InputBlockedException? blocked = null;

        foreach (var key in ReleasableModifiers)
        {
            if (!sink.IsKeyDown((int)key))
                continue;
            var release = TrySendKey(key, true);
            blocked ??= release;
            released++;
        }

        foreach (var (button, key) in ReleasableButtons)
        {
            if (!sink.IsKeyDown((int)key))
                continue;
            var (_, up, data) = Mouse.GetButtonFlags(button);
            var release = Mouse.TrySendMouseEvent(up, data);
            blocked ??= release;
            released++;
        }

        InputSink.ThrowIfBlocked(blocked);
        return released;
    }

    static void PressDown(KeyCode key, KeyCode[] pressed, ref int count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SendKey(key, false);
        pressed[count++] = key;
    }

    static void Execute(KeyAction action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case KeyComboAction combo:
                SendKeyCombo(combo.Modifiers, combo.Key, cancellationToken);
                break;
            case KeyPressAction press:
                for (var i = 0; i < press.Count; i++)
                    Press(press.Key, cancellationToken);
                break;
            case KeyTextAction text:
                SendText(text.Text, cancellationToken);
                break;
        }
    }

    static void Delay(int milliseconds, CancellationToken cancellationToken)
    {
        if (milliseconds > 0)
            AutomationWait.Ms(milliseconds, cancellationToken);
    }

    static void SendKey(KeyCode key, bool keyUp) => InputSink.ThrowIfBlocked(TrySendKey(key, keyUp));

    /// <summary>Sends one key event as <see cref="InputSink.TrySendInput"/> does.</summary>
    internal static InputBlockedException? TrySendKey(KeyCode key, bool keyUp) =>
        TrySendKey(key, NativeMethods.MapVirtualKeyW((uint)key, 0), IsExtendedKey(key), keyUp);

    /// <summary>Sends a key event with the scan code and extended-key flag given, not the usual ones of its key.</summary>
    internal static InputBlockedException? TrySendKey(KeyCode key, uint scan, bool extended, bool keyUp)
    {
        InputSink.ThrowIfRefused();
        uint flags = keyUp ? NativeConstants.KEYEVENTF_KEYUP : 0;
        if (extended)
            flags |= NativeConstants.KEYEVENTF_EXTENDEDKEY;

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
        return InputSink.Current.TrySendInput([input]);
    }

    static void SendTextViaSendInput(string text, int charDelay, CancellationToken cancellationToken)
    {
        Span<char> surrogateBuffer = stackalloc char[2];
        foreach (var rune in text.EnumerateRunes())
        {
            cancellationToken.ThrowIfCancellationRequested();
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
            var blocked = InputSink.Current.TrySendInput(inputs);
            // Its key-downs come first, so a character that Windows took in part is still down.
            if (blocked is { EventsTaken: > 0 and var taken })
                InputSink.Current.TrySendInput(inputs[Math.Max(taken, inputs.Length / 2)..]);
            InputSink.ThrowIfBlocked(blocked);
            Delay(charDelay, cancellationToken);
        }
    }

    static void SendTextViaWmChar(string text, CancellationToken cancellationToken)
    {
        var sink = WindowInputSink.Current;
        var hwnd = sink.ForegroundWindow();
        if (sink.FocusWindow(hwnd) is var focus and not 0)
            hwnd = focus;

        foreach (var ch in text)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = sink.Post(hwnd, NativeConstants.WM_CHAR, ch, 0);
            // Without a foreground window the character lands in this thread's own queue, where nobody reads it.
            if (hwnd == 0)
                error = NativeMethods.ERROR_INVALID_WINDOW_HANDLE;
            InputSink.ThrowIfBlocked(InputSink.Blocked(1, new InputAnswer(error == 0 ? 1 : 0, error)));
        }
    }

    internal static bool IsExtendedKey(KeyCode key) =>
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

        throw new ArgumentException($"Unknown key name: '{name}'") { Data = { ["KeyName"] = name } };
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
            ["decimal"] = KeyCode.NumPadDecimal,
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
