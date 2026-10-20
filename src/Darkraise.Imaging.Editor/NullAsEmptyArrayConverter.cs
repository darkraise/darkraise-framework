using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Reads a <c>null</c> where a settings file should hold an <see cref="ImmutableArray{T}"/> as an empty array. The
/// built-in converter refuses a null token for the struct before any init accessor can normalise it, so one
/// hand-edited <c>null</c> would fail the whole record, and a store that falls back per section would reset every
/// member beside it. Applied with <c>[JsonConverter]</c> to each array member, as
/// <see cref="LenientEnumConverter{TEnum}"/> is to the enums. Elements are read and written through the options'
/// own type information, so a host's source-generated context handles them as it handles the rest of the file.
/// </summary>
public sealed class NullAsEmptyArrayConverter<T> : JsonConverter<ImmutableArray<T>>
{
    public override bool HandleNull => true;

    public override ImmutableArray<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return [];
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException($"Expected an array or null, not {reader.TokenType}.");
        var element = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
        var items = ImmutableArray.CreateBuilder<T>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            items.Add(JsonSerializer.Deserialize(ref reader, element)!);
        return items.ToImmutable();
    }

    public override void Write(Utf8JsonWriter writer, ImmutableArray<T> value, JsonSerializerOptions options)
    {
        var element = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
        writer.WriteStartArray();
        if (!value.IsDefault)
            foreach (var item in value)
                JsonSerializer.Serialize(writer, item, element);
        writer.WriteEndArray();
    }
}
