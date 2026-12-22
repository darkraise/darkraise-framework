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
    /// <exception cref="InputBlockedException">
    /// Windows did not take every event, and <see cref="AutomationSettings.ThrowOnBlockedInput"/> is set.
    /// </exception>
    public void SendInput(INPUT[] inputs) => ThrowIfBlocked(TrySendInput(inputs));

    /// <summary>
    /// Injects <paramref name="inputs"/> as <see cref="SendInput"/> does, but returns its
    /// <see cref="InputBlockedException"/> instead of throwing it, for a release that must not hide another exception and
    /// for the thread of a keyboard hook.
    /// </summary>
    /// <exception cref="InvalidOperationException">Real input is refused; nothing was injected.</exception>
    public InputBlockedException? TrySendInput(INPUT[] inputs)
    {
        // Checked here as well as by callers, so no sink a test or host installs can inject while input is refused.
        ThrowIfRefused();
        return Blocked(inputs.Length, SendInputCore(inputs));
    }

    /// <summary>Moves the cursor, unless real input is refused.</summary>
    /// <exception cref="InvalidOperationException">Real input is refused; the cursor did not move.</exception>
    /// <exception cref="InputBlockedException">
    /// Windows did not move the cursor, and <see cref="AutomationSettings.ThrowOnBlockedInput"/> is set.
    /// </exception>
    public void SetCursorPos(int x, int y)
    {
        ThrowIfRefused();
        ThrowIfBlocked(Blocked(1, SetCursorPosCore(x, y)));
    }

    /// <summary>What to throw for <paramref name="answer"/> to a call of so many events, or null for nothing.</summary>
    internal static InputBlockedException? Blocked(int events, InputAnswer answer) =>
        answer.Taken < events && AutomationSettings.ThrowOnBlockedInput ? new(events, answer.Taken, answer.Error) : null;

    internal static void ThrowIfBlocked(InputBlockedException? blocked)
    {
        if (blocked is not null)
            throw blocked;
    }

    protected virtual InputAnswer SendInputCore(INPUT[] inputs)
    {
        var taken = (int)NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        return new InputAnswer(taken, Marshal.GetLastPInvokeError());
    }

    protected virtual InputAnswer SetCursorPosCore(int x, int y) =>
        NativeMethods.SetCursorPos(x, y) ? new InputAnswer(1, 0) : new InputAnswer(0, Marshal.GetLastPInvokeError());

    public virtual AutoPoint GetCursorPos()
    {
        NativeMethods.GetCursorPos(out var pt);
        return new AutoPoint(pt.X, pt.Y);
    }

    /// <summary>Whether a key or mouse button is physically down right now, by virtual-key code.</summary>
    public virtual bool IsKeyDown(int virtualKey) => (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;
}

/// <summary>
/// What Windows answered a call: how many events it took, and its error, which counts only when that was not all of them.
/// </summary>
internal readonly record struct InputAnswer(int Taken, int Error);
