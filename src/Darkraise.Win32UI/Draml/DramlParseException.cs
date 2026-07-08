namespace Darkraise.Win32UI.Draml;

/// <summary>
/// Thrown for any draml markup problem — malformed XML, unknown element or attribute,
/// unconvertible value, or an unresolvable binding/command. Carries the source position.
/// </summary>
public sealed class DramlParseException(string message, int line, int column) : Exception($"{message} (line {line})")
{
    public int Line { get; } = line;

    public int Column { get; } = column;
}
