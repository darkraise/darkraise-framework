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
    public T ReadConfig<T>(string filePath)
        where T : class, new()
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return JsonSerializer.Deserialize<T>(stream, Constants.ConfigSerializerOptions) ?? new();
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
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        // The temp name is unique per write so a concurrent writer cannot delete the file
        // this one is still streaming into.
        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, config, Constants.ConfigSerializerOptions, cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            // Serialize fully before touching the target: a crash mid-write leaves the
            // previous config intact instead of a truncated file.
            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            DeleteIfExists(tempPath);
            throw;
        }
    }

    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    public void WriteConfig<T>(string filePath, T config)
        where T : class, new()
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, config, Constants.ConfigSerializerOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            DeleteIfExists(tempPath);
            throw;
        }
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: a leftover temp file must not mask the original failure.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }
}
