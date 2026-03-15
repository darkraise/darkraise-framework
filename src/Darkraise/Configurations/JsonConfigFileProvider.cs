using System.Text.Json;

namespace Darkraise.Configurations;

public class JsonConfigFileProvider : IConfigFileProvider
{
    public async Task<T> ReadConfigAsync<T>(string filePath, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await JsonSerializer.DeserializeAsync<T>(stream, cancellationToken: cancellationToken) ?? new();
    }

    public async Task WriteConfigAsync<T>(string filePath, T config, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        await using var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(stream, config, Constants.ConfigSerializerOptions, cancellationToken);
    }
}
