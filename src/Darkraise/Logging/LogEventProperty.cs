namespace Darkraise.Logging;

/// <summary>
/// Represents a key-value property attached to a log event.
/// </summary>
/// <param name="Name">The property name.</param>
/// <param name="Value">The property value.</param>
public readonly record struct LogEventProperty(string Name, object? Value)
{
    public override string ToString() => $"{Name}={Value}";
}
