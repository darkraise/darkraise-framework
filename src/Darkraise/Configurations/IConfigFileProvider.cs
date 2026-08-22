using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.Configurations;

public interface IConfigFileProvider
{
    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    Task<T> ReadConfigAsync<T>(string filePath, CancellationToken cancellationToken = default)
        where T : class, new();

    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    Task WriteConfigAsync<T>(string filePath, T config, CancellationToken cancellationToken = default)
        where T : class, new();

    /// <summary>
    /// Synchronous read used by sync APIs such as <see cref="AppConfig{TCfg}"/>'s constructor.
    /// Implementations should override this rather than let the default block on <see cref="ReadConfigAsync{T}"/>.
    /// </summary>
    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    T ReadConfig<T>(string filePath)
        where T : class, new() => ReadConfigAsync<T>(filePath).GetAwaiter().GetResult();

    /// <summary>
    /// Synchronous write used by sync APIs such as <see cref="AppConfig{TCfg}.Save"/>.
    /// Implementations should override this rather than let the default block on <see cref="WriteConfigAsync{T}"/>.
    /// </summary>
    [RequiresUnreferencedCode(
        "Config (de)serialization uses reflection-based System.Text.Json over the open generic config type; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Config (de)serialization uses reflection-based System.Text.Json which requires runtime code generation."
    )]
    void WriteConfig<T>(string filePath, T config)
        where T : class, new() => WriteConfigAsync(filePath, config).GetAwaiter().GetResult();
}
