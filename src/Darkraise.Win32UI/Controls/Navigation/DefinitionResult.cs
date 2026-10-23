namespace Darkraise.Win32UI.Controls.Navigation;

using System;

/// <summary>
/// Where a definition is, or why there is none. A result with neither <see cref="Document"/> nor
/// <see cref="Message"/> is a target in the asking document; a <see cref="Document"/> is the host's key for
/// another one, handed to the host through <see cref="CodeDisplay.DefinitionRequested"/>; a
/// <see cref="Message"/> is shown to the user instead of a jump.
/// </summary>
public sealed class DefinitionResult
{
    public string? Document { get; init; }

    /// <summary>The 0-based target line.</summary>
    public int Line { get; init; }

    /// <summary>The 0-based target column.</summary>
    public int Column { get; init; }

    public string? Message { get; init; }

    public static DefinitionResult InThisDocument(int line, int column) => new() { Line = line, Column = column };

    public static DefinitionResult InDocument(string document, int line, int column)
    {
        ArgumentException.ThrowIfNullOrEmpty(document);
        return new()
        {
            Document = document,
            Line = line,
            Column = column,
        };
    }

    public static DefinitionResult Missing(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return new() { Message = message };
    }
}
