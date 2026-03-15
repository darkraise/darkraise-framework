namespace Darkraise.Settings;

/// <summary>
/// Interface for application settings persistence.
/// </summary>
public interface IApplicationSettings
{
    /// <summary>
    /// Saves the current settings to persistent storage.
    /// </summary>
    void Save();

    /// <summary>
    /// Saves the current settings asynchronously.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SaveAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Generic interface for typed application settings.
/// </summary>
/// <typeparam name="TSettings">The settings type.</typeparam>
public interface IApplicationSettings<TSettings> : IApplicationSettings
    where TSettings : new()
{
    /// <summary>
    /// Gets the settings instance.
    /// </summary>
    TSettings Settings { get; }
}
