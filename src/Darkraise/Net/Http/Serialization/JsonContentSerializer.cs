using System.Diagnostics.CodeAnalysis;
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

    [RequiresUnreferencedCode(
        "JSON serialization uses reflection over arbitrary types; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("JSON serialization uses reflection over arbitrary types which requires runtime code generation.")]
    public string Serialize<T>(T value) => JsonSerializer.Serialize(value, _options);

    [RequiresUnreferencedCode(
        "JSON serialization uses reflection over arbitrary types; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("JSON serialization uses reflection over arbitrary types which requires runtime code generation.")]
    public byte[] SerializeToBytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, _options);

    [RequiresUnreferencedCode(
        "JSON deserialization uses reflection over arbitrary types; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("JSON deserialization uses reflection over arbitrary types which requires runtime code generation.")]
    public T? Deserialize<T>(string content) => JsonSerializer.Deserialize<T>(content, _options);

    [RequiresUnreferencedCode(
        "JSON serialization uses reflection over arbitrary types; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("JSON serialization uses reflection over arbitrary types which requires runtime code generation.")]
    public HttpContent ToHttpContent<T>(T value)
    {
        var bytes = SerializeToBytes(value);
        return new ByteArrayContent(bytes)
        {
            Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(ContentType) { CharSet = "utf-8" } },
        };
    }
}
