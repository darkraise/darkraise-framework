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
}
