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

    public Func<KeyboardHookData, char?> TypedChar { get; init; } = ResolveTypedChar;

    public Action<int> Erase { get; init; } =
        count =>
        {
            for (var i = 0; i < count; i++)
                Keyboard.Press(KeyCode.Back);
        };

    // ToUnicodeEx resolves the character under the active keyboard layout (US, UK, German, …). Flag 4 leaves the
    // keyboard's pending dead-key state alone: this runs for every key while an autotext trigger exists, in every
    // application, and must not swallow the first half of an accented character.
    const uint LeaveKeyboardStateAlone = 4;

    static unsafe char? ResolveTypedChar(KeyboardHookData data)
    {
        var keyState = new byte[256];
        var chars = new char[4];
        fixed (byte* state = keyState)
        fixed (char* text = chars)
        {
            NativeMethods.GetKeyboardState(state);
            var layout = NativeMethods.GetKeyboardLayout(0);
            var result = NativeMethods.ToUnicodeEx(
                (uint)data.Key,
                data.ScanCode,
                state,
                text,
                chars.Length,
                LeaveKeyboardStateAlone,
                layout
            );
            return result == 1 ? chars[0] : null;
        }
    }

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
