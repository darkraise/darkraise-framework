using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Configurations;

public class AppConfig<T> : IAppConfig<T>
    where T : class, new()
{
    private readonly IConfigFileProvider _fileProvider;
    private readonly string _filePath;
    private readonly T _value;

    public T Value => _value;

    private AppConfig(IConfigFileProvider fileProvider, string filePath, T value)
    {
        _fileProvider = fileProvider;
        _filePath = filePath;
        _value = value;
    }

    /// <summary>
    /// Creates a new AppConfig instance asynchronously.
    /// </summary>
    [RequiresUnreferencedCode(
        "AppConfig uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("AppConfig uses reflection-based System.Text.Json which requires runtime code generation.")]
    public static async Task<AppConfig<T>> CreateAsync(
        IConfigFileProvider fileProvider,
        string? filePath = null,
        CancellationToken cancellationToken = default
    )
    {
        var path = filePath ?? $"{AppDomain.CurrentDomain.FriendlyName}.config";
        T value;

        if (File.Exists(path))
        {
            value = await fileProvider.ReadConfigAsync<T>(path, cancellationToken);
        }
        else
        {
            value = new();
            await fileProvider.WriteConfigAsync(path, value, cancellationToken);
        }

        return new AppConfig<T>(fileProvider, path, value);
    }

    /// <summary>
    /// Creates a new AppConfig instance synchronously by reading on the current thread.
    /// Prefer <see cref="CreateAsync"/> to avoid blocking.
    /// </summary>
    [RequiresUnreferencedCode(
        "AppConfig uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("AppConfig uses reflection-based System.Text.Json which requires runtime code generation.")]
    public AppConfig(IConfigFileProvider fileProvider, string? filePath = null)
    {
        _fileProvider = fileProvider;
        _filePath = filePath ?? $"{AppDomain.CurrentDomain.FriendlyName}.config";

        if (File.Exists(_filePath))
        {
            _value = ReadViaProvider();
        }
        else
        {
            _value = new();
            Save();
        }
    }

    [RequiresUnreferencedCode(
        "AppConfig uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("AppConfig uses reflection-based System.Text.Json which requires runtime code generation.")]
    private T ReadViaProvider() => _fileProvider.ReadConfig<T>(_filePath);

    [RequiresUnreferencedCode(
        "AppConfig uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("AppConfig uses reflection-based System.Text.Json which requires runtime code generation.")]
    public void Save()
    {
        // Route through the provider — writing JSON directly here would corrupt
        // configs managed by a non-JSON provider.
        _fileProvider.WriteConfig(_filePath, _value);
    }

    [RequiresUnreferencedCode(
        "AppConfig uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("AppConfig uses reflection-based System.Text.Json which requires runtime code generation.")]
    public Task SaveAsync()
    {
        return _fileProvider.WriteConfigAsync(_filePath, _value);
    }
}
