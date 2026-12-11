using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.Configurations;

public interface IConfigFileProvider
{
    Task<T> ReadConfigAsync<T>(string filePath, CancellationToken cancellationToken = default)
        where T : class, new();

    Task WriteConfigAsync<T>(string filePath, T config, CancellationToken cancellationToken = default)
        where T : class, new();

    /// <summary>
    /// Synchronous read used by sync APIs such as <see cref="AppConfig{TCfg}"/>'s constructor.
    /// Implementations should override this rather than let the default block on <see cref="ReadConfigAsync{T}"/>.
    /// </summary>
    T ReadConfig<T>(string filePath)
        where T : class, new() => ReadConfigAsync<T>(filePath).GetAwaiter().GetResult();

    /// <summary>
    /// Synchronous write used by sync APIs such as <see cref="AppConfig{TCfg}.Save"/>.
    /// Implementations should override this rather than let the default block on <see cref="WriteConfigAsync{T}"/>.
    /// </summary>
    void WriteConfig<T>(string filePath, T config)
        where T : class, new() => WriteConfigAsync(filePath, config).GetAwaiter().GetResult();
}
