using System.ComponentModel;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// Thrown by <see cref="Mouse"/>, <see cref="Keyboard"/> and <see cref="Clipboard"/> while
/// <see cref="AutomationSettings.ThrowOnBlockedInput"/> is set, when Windows does not take all the input of a call. The
/// desktop may be locked or show a secure prompt, or the window that would get the input belongs to a program with higher
/// rights; Windows does not say which.
/// </summary>
/// <param name="eventCount">How many events the call gave to Windows.</param>
/// <param name="eventsTaken">How many of them Windows took.</param>
/// <param name="error">The Win32 error, or 0 when Windows gave none.</param>
public sealed class InputBlockedException(int eventCount, int eventsTaken, int error)
    : Win32Exception(error, Describe(eventCount, eventsTaken, error))
{
    /// <summary>
    /// How many events the call gave to Windows: one for a press, a release, a turn of the wheel or a move of the cursor,
    /// two or four for a typed character.
    /// </summary>
    public int EventCount { get; } = eventCount;

    /// <summary>How many of the events Windows took, counted from the first.</summary>
    public int EventsTaken { get; } = eventsTaken;

    static string Describe(int eventCount, int eventsTaken, int error)
    {
        var taken = $"Windows took {eventsTaken} of {eventCount} input events";
        return error == 0 ? $"{taken} and gave no error code." : $"{taken}. Error {error}: {new Win32Exception(error).Message}";
    }
}
