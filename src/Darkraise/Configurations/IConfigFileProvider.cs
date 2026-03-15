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
}
