using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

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
