using System.Text;
using System.Text.Json;

namespace Darkraise.Net.Http.Serialization;

public sealed class JsonContentSerializer : IContentSerializer
{
    private readonly JsonSerializerOptions _options;

    public string ContentType => Http.ContentType.Json;

    public JsonContentSerializer(JsonSerializerOptions? options = null)
    {
        _options = options ?? Constants.DefaultSerializerOptions;
    }

    public string Serialize<T>(T value) => JsonSerializer.Serialize(value, _options);

    public byte[] SerializeToBytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, _options);

    public T? Deserialize<T>(string content) => JsonSerializer.Deserialize<T>(content, _options);

    public HttpContent ToHttpContent<T>(T value)
    {
        var bytes = SerializeToBytes(value);
        return new ByteArrayContent(bytes)
        {
            Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(ContentType) { CharSet = "utf-8" } },
        };
    }
}
