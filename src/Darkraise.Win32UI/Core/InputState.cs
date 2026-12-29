namespace Darkraise.Win32UI.Core;

/// <summary>
/// Whether a modifier or other key is physically down right now.
/// <para>Every control that branches on a held key — Shift for a coarse step, Shift for a reverse
/// find, Ctrl for toggle-select, Space for a pan-drag — asks here rather than calling
/// <see cref="NativeMethods.GetKeyState"/> itself. The reason is that the answer is machine-global:
/// it is whatever the person at the keyboard happens to be holding, which a headless test cannot
/// control and has no business depending on. Routing every read through one place is what lets a
/// test suite state, once, that nothing is held.</para>
/// <para>Controls that need to drive a modifier deliberately still take it as a parameter (see
/// <c>Slider.OnKeyDown(int, bool)</c>); this is the floor under those, for the far larger number of
/// sites that have no such seam.</para>
/// </summary>
internal static class InputState
{
    /// <summary>
    /// The pointer's position in screen pixels: the driver's answer when the process is driven by posted input
    /// (<see cref="Controls.Window.DrivenCursorPosition"/>), else the real cursor. Controls ask here rather than
    /// calling <see cref="NativeMethods.GetCursorPos"/> themselves, for the reason <see cref="IsKeyDown"/> exists.
    /// </summary>
    internal static bool GetCursorPos(out POINT point)
    {
        if (KeyPointer is { KeyboardPointer: not null } keys)
        {
            point = keys.KeyboardPointerOnScreen();
            return true;
        }

        return GetRealCursorPos(out point);
    }

    /// <summary>The router whose pointer is moved by keys now (<see cref="Controls.Window.KeyboardPointerKey"/>), or null.</summary>
    internal static InputRouter? KeyPointer { get; set; }

    /// <summary>The cursor itself, also while a pointer moved by keys stands in for it.</summary>
    internal static bool GetRealCursorPos(out POINT point)
    {
        if (Controls.Window.DrivenCursorPosition?.Invoke() is var (x, y))
        {
            point = new POINT { X = x, Y = y };
            return true;
        }

        return NativeMethods.GetCursorPos(out point);
    }

    /// <summary>
    /// Test seam: answers every <see cref="IsKeyDown"/> query instead of the OS. The test assembly
    /// installs one at module load, so no test can be decided by a key someone was holding while it
    /// ran. Null in production, where the real keyboard is the only correct answer.
    /// </summary>
    internal static Func<int, bool>? KeyDownOverrideForTest { get; set; }

    /// <param name="virtualKey">A Win32 virtual-key code (VK_SHIFT is 0x10, VK_CONTROL 0x11, …).</param>
    internal static bool IsKeyDown(int virtualKey) =>
        KeyPointer?.KeyboardPointerKeyState(virtualKey) is { } byPointer ? byPointer
        : KeyDownOverrideForTest is { } probe ? probe(virtualKey)
        : Controls.Window.DrivenKeyState?.Invoke(virtualKey) ?? (NativeMethods.GetKeyState(virtualKey) & 0x8000) != 0;

    /// <summary>
    /// Whether a key-down is Ctrl+A. Windows reports AltGr as Ctrl with Alt, and AltGr+A types a letter on many layouts.
    /// </summary>
    internal static bool IsSelectAll(int virtualKey) => virtualKey == 'A' && IsKeyDown(0x11) && !IsKeyDown(0x12);
}
