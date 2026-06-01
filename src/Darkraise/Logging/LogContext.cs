namespace Darkraise.Logging;

/// <summary>
/// Provides ambient context for log enrichment.
/// Properties added to the context are included in all log events on the current async flow.
/// </summary>
public static class LogContext
{
    private static readonly AsyncLocal<ImmutableDict?> ContextProperties = new();

    /// <summary>
    /// Gets the current context properties.
    /// </summary>
    public static IReadOnlyDictionary<string, object?> Properties => ContextProperties.Value?.Data ?? ImmutableDict.Empty.Data;

    /// <summary>
    /// Adds or updates a property in the current context.
    /// </summary>
    /// <param name="name">The property name.</param>
    /// <param name="value">The property value.</param>
    /// <returns>A disposable that removes the property when disposed.</returns>
    public static IDisposable PushProperty(string name, object? value)
    {
        var previous = ContextProperties.Value;
        var newDict = (previous?.Data ?? new Dictionary<string, object?>()).ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
        newDict[name] = value;
        ContextProperties.Value = new ImmutableDict(newDict);

        return new RestoreScope(previous);
    }

    /// <summary>
    /// Adds multiple properties to the current context.
    /// </summary>
    /// <param name="properties">The properties to add.</param>
    /// <returns>A disposable that removes the properties when disposed.</returns>
    public static IDisposable PushProperties(params LogEventProperty[] properties)
    {
        var previous = ContextProperties.Value;
        var newDict = (previous?.Data ?? new Dictionary<string, object?>()).ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

        foreach (var prop in properties)
        {
            newDict[prop.Name] = prop.Value;
        }

        ContextProperties.Value = new ImmutableDict(newDict);
        return new RestoreScope(previous);
    }

    /// <summary>
    /// Gets all context properties as LogEventProperty instances.
    /// </summary>
    /// <returns>The context properties.</returns>
    public static IEnumerable<LogEventProperty> GetProperties()
    {
        var dict = ContextProperties.Value?.Data;
        if (dict == null)
            yield break;

        foreach (var kvp in dict)
        {
            yield return new LogEventProperty(kvp.Key, kvp.Value);
        }
    }

    /// <summary>
    /// Clears all properties from the current context.
    /// </summary>
    public static void Clear()
    {
        ContextProperties.Value = null;
    }

    /// <summary>
    /// Immutable snapshot of context properties. Each PushProperty creates a new instance
    /// so that forked async flows do not share mutable state.
    /// </summary>
    private sealed class ImmutableDict(Dictionary<string, object?> data)
    {
        public static readonly ImmutableDict Empty = new([]);
        public IReadOnlyDictionary<string, object?> Data { get; } = data;
    }

    private sealed class RestoreScope(ImmutableDict? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            ContextProperties.Value = previous;
        }
    }
}
