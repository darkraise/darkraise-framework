using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Serialization;

namespace Darkraise.Configurations;

public class JsonConfigFileProvider(IJsonTypeInfoResolver? resolver = null) : IConfigFileProvider
{
    private readonly JsonSerializerOptions _options = JsonResolution.Create(Constants.ConfigSerializerOptions, resolver);

    public async Task<T> ReadConfigAsync<T>(string filePath, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await JsonSerializer.DeserializeAsync(stream, JsonResolution.For<T>(_options), cancellationToken) ?? new();
    }

    public T ReadConfig<T>(string filePath)
        where T : class, new()
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return JsonSerializer.Deserialize(stream, JsonResolution.For<T>(_options)) ?? new();
    }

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
                await JsonSerializer.SerializeAsync(stream, config, JsonResolution.For<T>(_options), cancellationToken);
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
                JsonSerializer.Serialize(stream, config, JsonResolution.For<T>(_options));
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
