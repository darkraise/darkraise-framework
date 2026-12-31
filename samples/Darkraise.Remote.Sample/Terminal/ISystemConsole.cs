namespace Darkraise.Remote.Sample;

/// <summary>What .NET's console has no call for, of one operating system.</summary>
internal interface ISystemConsole
{
    /// <summary>Has every key arrive as it is and without an echo. Without a terminal at the input it does nothing there.</summary>
    void EnterRawMode(bool dropsInput);

    /// <summary>Puts the mode back that the terminal had. Any thread may call it, as often as it likes.</summary>
    void Restore();

    /// <summary>Shows a text on the error output.</summary>
    void Show(string text);

    /// <summary>Waits for input, as UTF-8 where a person types it, and returns how much there is, or 0 at its end.</summary>
    int Read(byte[] buffer);
}
