using System.Text.Json.Serialization;

namespace Darkraise.Net.ProxyProviders;

/// <summary>
/// Source-generated JSON metadata for the proxy-provider response DTOs, so proxy fetching works under
/// NativeAOT / trimming (where reflection-based deserialization is disabled). Mirrors each provider's
/// former <c>JsonSerializerOptions</c>
/// (<see cref="System.Text.Json.Serialization.JsonSourceGenerationOptionsAttribute.PropertyNameCaseInsensitive"/>)
/// to keep wire parsing identical across AOT and JIT builds.
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GimmeProxyResponse))]
[JsonSerializable(typeof(OpenProxyResponse))]
[JsonSerializable(typeof(OpenProxyDataItem))]
[JsonSerializable(typeof(PubProxyResponse))]
[JsonSerializable(typeof(PubProxyItem))]
internal sealed partial class ProxyJsonContext : JsonSerializerContext;
