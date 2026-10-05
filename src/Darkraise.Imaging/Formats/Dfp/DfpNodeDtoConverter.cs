using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Imaging.Formats.Dfp;

// Owns the "kind" discriminator for the DfpNodeDto hierarchy. STJ's built-in [JsonPolymorphic] handles known
// discriminators but cannot map an *unknown* one to a chosen type; doc 10 requires an unrecognized node kind
// to import as DfpUnknownDto carrying verbatim JSON. So dispatch is manual: known kinds strip the discriminator
// and (de)serialize the concrete DTO via its own source-gen metadata (reflection-free, AOT-safe); any other
// kind becomes a DfpUnknownDto. Nested DfpNodeDto members (group children) recurse back through this converter.
internal sealed class DfpNodeDtoConverter : JsonConverter<DfpNodeDto>
{
    private const string Discriminator = "kind";

    public override DfpNodeDto Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        string kind =
            root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(Discriminator, out var k)
            && k.ValueKind == JsonValueKind.String
                ? k.GetString()!
                : "";

        return kind switch
        {
            "raster" => ReadConcrete<DfpRasterDto>(root, options),
            "group" => ReadConcrete<DfpGroupDto>(root, options),
            "adjustment" => ReadConcrete<DfpAdjustmentDto>(root, options),
            "liveFilter" => ReadConcrete<DfpLiveFilterDto>(root, options),
            "fill" => ReadConcrete<DfpFillDto>(root, options),
            "text" => ReadConcrete<DfpTextDto>(root, options),
            "shape" => ReadConcrete<DfpShapeDto>(root, options),
            "placed" => ReadConcrete<DfpPlacedDto>(root, options),
            "linked" => ReadConcrete<DfpLinkedDto>(root, options),
            _ => ReadUnknown(root),
        };
    }

    public override void Write(
        Utf8JsonWriter writer,
        DfpNodeDto value,
        JsonSerializerOptions options
    )
    {
        switch (value)
        {
            case DfpUnknownDto u:
                WriteUnknown(writer, u);
                break;
            case DfpRasterDto r:
                WriteConcrete(writer, r, "raster", options);
                break;
            case DfpGroupDto g:
                WriteConcrete(writer, g, "group", options);
                break;
            case DfpAdjustmentDto a:
                WriteConcrete(writer, a, "adjustment", options);
                break;
            case DfpLiveFilterDto lf:
                WriteConcrete(writer, lf, "liveFilter", options);
                break;
            case DfpFillDto f:
                WriteConcrete(writer, f, "fill", options);
                break;
            case DfpTextDto t:
                WriteConcrete(writer, t, "text", options);
                break;
            case DfpShapeDto s:
                WriteConcrete(writer, s, "shape", options);
                break;
            case DfpLinkedDto l: // derived: must precede DfpPlacedDto
                WriteConcrete(writer, l, "linked", options);
                break;
            case DfpPlacedDto p:
                WriteConcrete(writer, p, "placed", options);
                break;
            default:
                throw new JsonException($"Unhandled DfpNodeDto subtype '{value.GetType().Name}'.");
        }
    }

    private static T ReadConcrete<T>(JsonElement root, JsonSerializerOptions options)
        where T : DfpNodeDto
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.NameEquals(Discriminator))
                    continue;
                prop.WriteTo(writer);
            }
            writer.WriteEndObject();
        }

        var typeInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
        var reader = new Utf8JsonReader(buffer.WrittenSpan);
        return JsonSerializer.Deserialize(ref reader, typeInfo)!;
    }

    private static void WriteConcrete<T>(
        Utf8JsonWriter writer,
        T value,
        string kind,
        JsonSerializerOptions options
    )
        where T : DfpNodeDto
    {
        var typeInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
        var element = JsonSerializer.SerializeToElement(value, typeInfo);

        writer.WriteStartObject();
        writer.WriteString(Discriminator, kind);
        foreach (var prop in element.EnumerateObject())
            prop.WriteTo(writer);
        writer.WriteEndObject();
    }

    private static DfpUnknownDto ReadUnknown(JsonElement root)
    {
        uint id = 0;
        if (
            root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("id", out var idEl)
            && idEl.ValueKind == JsonValueKind.Number
            && idEl.TryGetUInt32(out var parsed)
        )
        {
            id = parsed;
        }
        return new DfpUnknownDto { Id = id, Raw = root.Clone() };
    }

    private static void WriteUnknown(Utf8JsonWriter writer, DfpUnknownDto u)
    {
        if (u.Raw.ValueKind == JsonValueKind.Object)
        {
            u.Raw.WriteTo(writer);
            return;
        }
        // A placeholder constructed without captured JSON still emits a valid, self-describing node.
        writer.WriteStartObject();
        writer.WriteString(Discriminator, "unknown");
        writer.WriteNumber("id", u.Id);
        writer.WriteEndObject();
    }
}
