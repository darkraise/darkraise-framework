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
            // This can run on the hook's own thread, so a key that Windows does not take is reported and never thrown.
            if (Keyboard.TrySendKey(data.Key, data.ScanCode, data.IsExtended, data.IsKeyUp) is { } blocked)
                AutomationFaults.Report("Autotext hold replay", blocked);
        };

    internal static char? ResolveTypedChar(KeyboardHookData data, Func<KeyCode, bool> isDown, bool capsLock, nint layout) =>
        TypedCharResolver.Resolve(data, isDown, capsLock, layout, composeDeadKeys: false) is { Length: 1 } text ? text[0] : null;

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
