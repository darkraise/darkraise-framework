namespace Darkraise.Remote.Sample;

/// <summary>What <c>connect</c> needs of the terminal that it runs in.</summary>
internal interface ITerminal
{
    /// <summary>Whether a person types the input. One that is redirected answers no question.</summary>
    bool IsInteractive { get; }

    TerminalSize Size { get; }

    /// <summary>The kind of terminal that this is, as in the variable <c>TERM</c>, or null when nothing says it.</summary>
    string? TerminalType { get; }

    /// <summary>
    /// Has every key arrive as it is, Ctrl+C too, without an echo, until the result is disposed. Without a person at the input
    /// that is left as it is.
    /// </summary>
    /// <param name="dropsInput">Whether what was typed before is dropped, so that it answers no question it did not see.</param>
    IDisposable EnterRawMode(bool dropsInput);

    /// <summary>Reads what is typed, or what a redirected input holds. 0 is its end. One call at a time.</summary>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);

    /// <summary>Writes what the shell has written, as it is.</summary>
    ValueTask WriteAsync(ReadOnlyMemory<byte> output, CancellationToken cancellationToken);

    /// <summary>
    /// Shows a text to the person, on the error output, so that the output has the shell's alone. What a server or a file has
    /// written is escaped by the caller.
    /// </summary>
    void Show(string text);

    /// <summary>Completes when the window has another size than this one, and returns it.</summary>
    Task<TerminalSize> WaitForSizeAsync(TerminalSize known, CancellationToken cancellationToken);
}
