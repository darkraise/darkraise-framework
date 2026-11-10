using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>A WinEvent as <see cref="TriggerManager"/> reads it.</summary>
internal delegate void WinEventCallback(uint eventType, nint hwnd, int idObject, int idChild);

/// <summary>The operating-system services a <see cref="TriggerManager"/> uses, replaceable in tests.</summary>
internal sealed class TriggerEnvironment
{
    public static TriggerEnvironment Default { get; } = new();

    public Func<Func<KeyboardHookData, bool>, IDisposable> KeyboardHook { get; init; } = LowLevelHook.SetKeyboardHook;

    public Func<Func<MouseHookData, bool>, IDisposable> MouseHook { get; init; } = LowLevelHook.SetMouseHook;

    public Func<WinEventCallback, IDisposable> WinEventHook { get; init; } =
        callback =>
            global::Darkraise.Win32UI.Automation.Triggers.WinEventHook.Hook(
                NativeConstants.EVENT_SYSTEM_FOREGROUND,
                NativeConstants.EVENT_OBJECT_NAMECHANGE,
                info => callback(info.EventType, info.Hwnd, info.ObjectId, info.ChildId)
            );

    public Func<ModifierKeys> Modifiers { get; init; } = ReadModifiers;

    public Func<nint> Foreground { get; init; } = NativeMethods.GetForegroundWindow;

    public Func<long> Milliseconds { get; init; } = () => Environment.TickCount64;

    public Func<IReadOnlyList<AutoRect>> Monitors { get; init; } = () => [.. ScreenInfo.All.Select(screen => screen.Rect)];

    public Func<KeyboardHookData, char?> TypedChar { get; init; } =
        data => ResolveTypedChar(data, Keyboard.IsPressed, CapsLockOn(), CurrentLayout());

    public Action<int> Erase { get; init; } =
        count =>
        {
            for (var i = 0; i < count; i++)
                Keyboard.Press(KeyCode.Back);
        };

    public Action<KeyboardHookData> Replay { get; init; } =
        data =>
        {
            if (data.IsKeyUp)
                Keyboard.KeyUp(data.Key);
            else
                Keyboard.KeyDown(data.Key);
        };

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

    // The hook runs on the TriggerManager thread, which never receives keyboard input, so its own key state
    // (GetKeyboardState) never has a modifier down: the state is built from the desktop's instead.
    internal static unsafe char? ResolveTypedChar(KeyboardHookData data, Func<KeyCode, bool> isDown, bool capsLock, nint layout)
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
        int result;
        fixed (byte* state = keyState)
        fixed (char* text = chars)
        {
            result = NativeMethods.ToUnicodeEx(
                (uint)data.Key,
                data.ScanCode,
                state,
                text,
                chars.Length,
                LeaveKeyboardStateAlone,
                layout
            );
        }
        // Backspace, Tab, Enter and Escape give control characters; the hook handles them as keys.
        return result == 1 && !char.IsControl(chars[0]) ? chars[0] : null;
    }

    internal static nint CurrentLayout() =>
        ForegroundLayout(
            NativeMethods.GetForegroundWindow(),
            window => NativeMethods.GetWindowThreadProcessId(window, out _),
            thread => NativeMethods.GetKeyboardLayout(thread)
        );

    // The hook thread never receives keyboard input, so its layout is not the one the user types with: it only stands
    // in when there is no foreground window or its thread reports no layout.
    internal static nint ForegroundLayout(nint foreground, Func<nint, uint> threadOf, Func<uint, nint> layoutOf)
    {
        var layout = foreground == 0 ? 0 : layoutOf(threadOf(foreground));
        return layout != 0 ? layout : layoutOf(0);
    }

    // GetAsyncKeyState, which the modifiers come from, has no toggle bit. GetKeyState's follows the desktop's CapsLock
    // on the hook thread too, as the gated TheTypedCharacter_FollowsShiftAndCapsLock_OnTheHookThread checks.
    static bool CapsLockOn() => (NativeMethods.GetKeyState((int)KeyCode.CapsLock) & 0x0001) != 0;

    static ModifierKeys ReadModifiers()
    {
        var modifiers = ModifierKeys.None;
        if (Keyboard.IsPressed(KeyCode.Control))
            modifiers |= ModifierKeys.Ctrl;
        if (Keyboard.IsPressed(KeyCode.Shift))
            modifiers |= ModifierKeys.Shift;
        if (Keyboard.IsPressed(KeyCode.Alt))
            modifiers |= ModifierKeys.Alt;
        if (Keyboard.IsPressed(KeyCode.LWin) || Keyboard.IsPressed(KeyCode.RWin))
            modifiers |= ModifierKeys.Win;
        return modifiers;
    }
}
