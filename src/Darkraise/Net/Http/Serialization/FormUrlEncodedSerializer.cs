using System.Collections.Concurrent;
using System.Reflection;

namespace Darkraise.Net.Http.Serialization;

public sealed class FormUrlEncodedSerializer : IContentSerializer
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();

    public string ContentType => Http.ContentType.FormUrlEncoded;

    public string Serialize<T>(T value)
    {
        var properties = GetProperties(typeof(T))
            .Select(p => new { p.Name, Value = p.GetValue(value) })
            .Where(x => x.Value is not null)
            .Select(x => $"{Uri.EscapeDataString(x.Name)}={Uri.EscapeDataString(x.Value!.ToString()!)}");
        return string.Join('&', properties);
    }

    public T? Deserialize<T>(string content)
    {
        throw new NotSupportedException("Form URL encoded deserialization is not supported.");
    }

    public HttpContent ToHttpContent<T>(T value)
    {
        if (value is IEnumerable<KeyValuePair<string, string>> pairs)
        {
            return new FormUrlEncodedContent(pairs);
        }

        var properties = GetProperties(typeof(T))
            .Select(p => new { p.Name, Value = p.GetValue(value) })
            .Where(x => x.Value is not null)
            .Select(x => new KeyValuePair<string, string>(x.Name, x.Value!.ToString()!));
        return new FormUrlEncodedContent(properties);
    }

    private static PropertyInfo[] GetProperties(Type type) =>
        _propertyCache.GetOrAdd(type, static t => t.GetProperties());
}
