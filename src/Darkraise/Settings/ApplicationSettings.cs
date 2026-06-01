using System.Text;
using System.Text.Json;

namespace Darkraise.Settings;

/// <summary>
/// JSON file-based application settings persistence.
/// </summary>
/// <typeparam name="TSettings">The settings type.</typeparam>
public class ApplicationSettings<TSettings> : IApplicationSettings<TSettings>
    where TSettings : new()
{
    private readonly string _filePath;
    private readonly TSettings _settings;
    private readonly SemaphoreSlim _asyncLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Gets the settings instance.
    /// </summary>
    public TSettings Settings => _settings;

    /// <summary>
    /// Creates a new ApplicationSettings instance.
    /// </summary>
    /// <param name="filePath">The path to the settings file. Defaults to {AppName}.config</param>
    public ApplicationSettings(string? filePath = null)
    {
        _filePath = filePath ?? $"{AppDomain.CurrentDomain.FriendlyName}.config";
        _settings = Load();
    }

    /// <summary>
    /// Saves the current settings to the file.
    /// </summary>
    public void Save()
    {
        _asyncLock.Wait();
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var content = JsonSerializer.Serialize(_settings, JsonOptions);
            File.WriteAllText(_filePath, content, Encoding.UTF8);
        }
        finally
        {
            _asyncLock.Release();
        }
    }

    /// <summary>
    /// Saves the current settings asynchronously.
    /// </summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _asyncLock.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var content = JsonSerializer.Serialize(_settings, JsonOptions);
            await File.WriteAllTextAsync(_filePath, content, Encoding.UTF8, cancellationToken);
        }
        finally
        {
            _asyncLock.Release();
        }
    }

    private TSettings Load()
    {
        if (!File.Exists(_filePath))
        {
            var settings = new TSettings();
            SaveInternal(settings);
            return settings;
        }

        try
        {
            var content = File.ReadAllText(_filePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<TSettings>(content, JsonOptions) ?? new TSettings();
        }
        catch (JsonException)
        {
            // If deserialization fails, return default settings
            return new TSettings();
        }
    }

    private void SaveInternal(TSettings settings)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var content = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_filePath, content, Encoding.UTF8);
    }
}
