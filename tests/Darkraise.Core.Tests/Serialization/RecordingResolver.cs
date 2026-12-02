using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Tests.Serialization;

/// <summary>
/// Records each type it is asked for, so a test can prove a configured resolver was consulted: under the JIT the
/// reflection fallback serializes a plain type identically, so the output alone cannot.
/// </summary>
internal sealed class RecordingResolver(IJsonTypeInfoResolver inner) : IJsonTypeInfoResolver
{
    private readonly ConcurrentQueue<Type> _requested = new();

    public IReadOnlyCollection<Type> Requested => _requested;

    public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
    {
        _requested.Enqueue(type);
        return inner.GetTypeInfo(type, options);
    }
}
