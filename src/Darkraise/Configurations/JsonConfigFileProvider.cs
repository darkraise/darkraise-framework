using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Darkraise.Configurations;

public class JsonConfigFileProvider : IConfigFileProvider
{
    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    public async Task<T> ReadConfigAsync<T>(string filePath, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await JsonSerializer.DeserializeAsync<T>(stream, cancellationToken: cancellationToken) ?? new();
    }

    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    public async Task WriteConfigAsync<T>(string filePath, T config, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        await using var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(stream, config, Constants.ConfigSerializerOptions, cancellationToken);
    }
}
