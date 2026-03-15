namespace Darkraise.Configurations;

[Obsolete("IniConfigFileProvider is not implemented. Use JsonConfigFileProvider instead.")]
public class IniConfigFileProvider : IConfigFileProvider
{
    public Task<T> ReadConfigAsync<T>(string filePath, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        throw new NotImplementedException();
    }

    public Task WriteConfigAsync<T>(string filePath, T config, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        throw new NotImplementedException();
    }
}
