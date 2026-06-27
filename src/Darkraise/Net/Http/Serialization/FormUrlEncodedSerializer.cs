using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Net.Http.Serialization;

public sealed class FormUrlEncodedSerializer : IContentSerializer
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();

    public string ContentType => Http.ContentType.FormUrlEncoded;

    [RequiresUnreferencedCode(
        "Form serialization reflects over the public properties of arbitrary types; supply source-generated metadata for trimming/AOT."
    )]
    [RequiresDynamicCode("Form serialization reflects over arbitrary types which may require runtime code generation.")]
    public string Serialize<T>(T value)
    {
        var properties = GetProperties(typeof(T))
            .Select(p => new { p.Name, Value = p.GetValue(value) })
            .Where(x => x.Value is not null)
            .Select(x => $"{Uri.EscapeDataString(x.Name)}={Uri.EscapeDataString(x.Value!.ToString()!)}");
        return string.Join('&', properties);
    }

    [RequiresUnreferencedCode(
        "Form deserialization reflects over the public properties of arbitrary types; supply source-generated metadata for trimming/AOT."
    )]
    [RequiresDynamicCode("Form deserialization reflects over arbitrary types which may require runtime code generation.")]
    public T? Deserialize<T>(string content)
    {
        throw new NotSupportedException("Form URL encoded deserialization is not supported.");
    }

    [RequiresUnreferencedCode(
        "Form serialization reflects over the public properties of arbitrary types; supply source-generated metadata for trimming/AOT."
    )]
    [RequiresDynamicCode("Form serialization reflects over arbitrary types which may require runtime code generation.")]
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

    private static PropertyInfo[] GetProperties(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type
    )
    {
        if (_propertyCache.TryGetValue(type, out var cached))
        {
            return cached;
        }

        return _propertyCache.GetOrAdd(type, type.GetProperties());
    }
}
