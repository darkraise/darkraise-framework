namespace Darkraise.Logging;

/// <summary>
/// Represents a logical operation scope for logging.
/// Properties added to a scope are included in all log events within that scope.
/// </summary>
public sealed class LogScope : IDisposable
{
    private static readonly AsyncLocal<LogScope?> CurrentScope = new();
    private readonly LogScope? _parent;
    private readonly List<LogEventProperty> _properties;
    private bool _disposed;

    private LogScope(LogScope? parent, IEnumerable<LogEventProperty> properties)
    {
        _parent = parent;
        _properties = [.. properties];
    }

    /// <summary>
    /// Gets the current active scope, if any.
    /// </summary>
    public static LogScope? Current => CurrentScope.Value;

    /// <summary>
    /// Gets the properties defined in this scope.
    /// </summary>
    public IReadOnlyList<LogEventProperty> Properties => _properties;

    /// <summary>
    /// Creates a new scope with the specified properties.
    /// </summary>
    /// <param name="properties">The properties to include in the scope.</param>
    /// <returns>A disposable scope object.</returns>
    public static LogScope Push(params LogEventProperty[] properties)
    {
        var scope = new LogScope(Current, properties);
        CurrentScope.Value = scope;
        return scope;
    }

    /// <summary>
    /// Creates a new scope with a single property.
    /// </summary>
    /// <param name="name">The property name.</param>
    /// <param name="value">The property value.</param>
    /// <returns>A disposable scope object.</returns>
    public static LogScope Push(string name, object? value)
    {
        return Push(new LogEventProperty(name, value));
    }

    /// <summary>
    /// Creates a new scope from a state object.
    /// </summary>
    /// <typeparam name="TState">The type of state object.</typeparam>
    /// <param name="state">The state object.</param>
    /// <returns>A disposable scope object.</returns>
    public static LogScope Push<TState>(TState state)
        where TState : notnull
    {
        var properties = ExtractProperties(state);
        return Push([.. properties]);
    }

    /// <summary>
    /// Gets all properties from the current scope chain.
    /// </summary>
    /// <returns>All properties from this scope and all parent scopes.</returns>
    public IEnumerable<LogEventProperty> GetAllProperties()
    {
        var scope = this;
        while (scope != null)
        {
            foreach (var property in scope._properties)
            {
                yield return property;
            }
            scope = scope._parent;
        }
    }

    /// <summary>
    /// Gets all properties from the current scope chain.
    /// </summary>
    /// <returns>All properties from the current scope and all parent scopes.</returns>
    public static IEnumerable<LogEventProperty> GetCurrentProperties()
    {
        return Current?.GetAllProperties() ?? [];
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CurrentScope.Value = _parent;
    }

    private static IEnumerable<LogEventProperty> ExtractProperties<TState>(TState state)
        where TState : notnull
    {
        if (state is IEnumerable<KeyValuePair<string, object?>> kvps)
        {
            foreach (var kvp in kvps)
            {
                yield return new LogEventProperty(kvp.Key, kvp.Value);
            }
        }
        else
        {
            yield return new LogEventProperty("Scope", state);
        }
    }
}
