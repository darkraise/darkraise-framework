using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.RateLimitation;

public interface ITrackingCache
{
    Task<T> Set<T>(string key, T value);
    Task<T> Get<T>(string key);
    Task<bool> Remove(string key);
    Task<bool> Exists(string key);
    Task<T> GetOrCreate<T>(string key, Func<Task<T>> valueFactory);
}
