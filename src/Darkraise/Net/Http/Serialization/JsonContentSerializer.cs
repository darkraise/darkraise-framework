using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Serialization;

namespace Darkraise.Net.Http.Serialization;

public sealed class JsonContentSerializer : IContentSerializer
{
    private readonly JsonSerializerOptions _options;

    public string ContentType => Http.ContentType.Json;

    public JsonContentSerializer(JsonSerializerOptions? options = null, IJsonTypeInfoResolver? resolver = null)
    {
        _options = JsonResolution.Create(options ?? Constants.DefaultSerializerOptions, resolver);
    }

    public string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonResolution.For<T>(_options));

    public byte[] SerializeToBytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonResolution.For<T>(_options));

    public T? Deserialize<T>(string content) => JsonSerializer.Deserialize(content, JsonResolution.For<T>(_options));

    public HttpContent ToHttpContent<T>(T value)
    {
        var bytes = SerializeToBytes(value);
        return new ByteArrayContent(bytes)
        {
            Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(ContentType) { CharSet = "utf-8" } },
        };
    }
}
