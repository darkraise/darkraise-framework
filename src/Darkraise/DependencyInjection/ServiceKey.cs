namespace Darkraise.DependencyInjection;

/// <summary>
/// Composite key for service registrations, combining a service type and an optional string key.
/// A null key represents a non-keyed (default) registration.
/// </summary>
public readonly record struct ServiceKey(Type ServiceType, string? Key)
{
    /// <inheritdoc />
    public override string ToString() =>
        Key is null ? ServiceType.Name : $"{ServiceType.Name}[{Key}]";
}
