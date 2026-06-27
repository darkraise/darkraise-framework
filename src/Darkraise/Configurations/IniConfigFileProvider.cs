using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Configurations;

[Obsolete("IniConfigFileProvider is not implemented. Use JsonConfigFileProvider instead.")]
public class IniConfigFileProvider : IConfigFileProvider
{
    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    public Task<T> ReadConfigAsync<T>(string filePath, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        throw new NotImplementedException();
    }

    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    public Task WriteConfigAsync<T>(string filePath, T config, CancellationToken cancellationToken = default)
        where T : class, new()
    {
        throw new NotImplementedException();
    }
}
