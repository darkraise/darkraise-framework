using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// The single point through which <see cref="Keyboard"/> and <see cref="Mouse"/> inject input and move or read
/// the cursor.
/// </summary>
/// <remarks>
/// Tests replace <see cref="Current"/> with a recorder so input code runs without touching the real desktop. The
/// instance is process-wide, so a test that replaces it must run with parallelization disabled.
/// </remarks>
internal class InputSink
{
    internal static InputSink Current { get; set; } = new();

    /// <summary>
    /// Throws while <see cref="AutomationSettings.RefuseRealInput"/> is in force. Callers run it before reaching
    /// <see cref="Current"/>, before any side effect such as a clipboard write; <see cref="SendInput"/> and
    /// <see cref="SetCursorPos"/> run it again, so a replaced sink records nothing for a refused call.
    /// </summary>
    internal static void ThrowIfRefused()
    {
        if (AutomationSettings.RealInputRefusal is { } message)
            throw new InvalidOperationException(message);
    }

    /// <summary>Injects <paramref name="inputs"/>, unless real input is refused.</summary>
    /// <exception cref="InvalidOperationException">Real input is refused; nothing was injected.</exception>
    public void SendInput(INPUT[] inputs)
    {
        // Checked here as well as by callers, so no sink a test or host installs can inject while input is refused.
        ThrowIfRefused();
        SendInputCore(inputs);
    }

    /// <summary>Moves the cursor, unless real input is refused.</summary>
    /// <exception cref="InvalidOperationException">Real input is refused; the cursor did not move.</exception>
    public void SetCursorPos(int x, int y)
    {
        ThrowIfRefused();
        SetCursorPosCore(x, y);
    }

    protected virtual void SendInputCore(INPUT[] inputs) =>
        _ = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    protected virtual void SetCursorPosCore(int x, int y) => NativeMethods.SetCursorPos(x, y);

    public virtual AutoPoint GetCursorPos()
    {
        NativeMethods.GetCursorPos(out var pt);
        return new AutoPoint(pt.X, pt.Y);
    }

    /// <summary>Whether a key or mouse button is physically down right now, by virtual-key code.</summary>
    public virtual bool IsKeyDown(int virtualKey) => (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;
}
