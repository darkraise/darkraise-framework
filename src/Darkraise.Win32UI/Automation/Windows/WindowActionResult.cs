namespace Darkraise.Win32UI.Automation.Windows;

/// <summary>
/// How a <see cref="WindowHandle"/> action that takes a token ended. Such an action posts its request and waits for the
/// window to show the effect, so a window that hangs holds it only until Windows knows that it does, about 5 s.
/// </summary>
public enum WindowActionResult
{
    /// <summary>The window is as asked and answers its messages.</summary>
    Done,

    /// <summary>
    /// The window went on answering its messages for a second and is still not as asked: it keeps a size of its own, for
    /// example, or Windows left another window in the foreground. A window that answers less than five times a second has
    /// until its sixth answer.
    /// </summary>
    NotReached,

    /// <summary>
    /// The window is not responding. A window already known to hang is asked nothing; one that hangs while the action waits
    /// carries the request out when it recovers.
    /// </summary>
    NotResponding,

    /// <summary>Windows refused the request: the window is gone, or its process is elevated and this one is not.</summary>
    Refused,
}
