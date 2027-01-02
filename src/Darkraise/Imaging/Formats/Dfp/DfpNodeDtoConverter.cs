using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Imaging.Formats.Dfp;

// Owns the "kind" discriminator for the DfpNodeDto hierarchy. STJ's built-in [JsonPolymorphic] handles known
// discriminators but cannot map an *unknown* one to a chosen type; doc 10 requires an unrecognized node kind
// to import as DfpUnknownDto carrying verbatim JSON. So dispatch is manual: known kinds (de)serialize the concrete DTO via its own source-gen metadata (reflection-free, AOT-safe); any other
// kind becomes a DfpUnknownDto. Nested DfpNodeDto members (group children) recurse back through this converter.
internal sealed class DfpNodeDtoConverter : JsonConverter<DfpNodeDto>
{
    private const string Discriminator = "kind";

    public override DfpNodeDto Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        KindOf(reader) switch
        {
            "raster" => ReadConcrete<DfpRasterDto>(ref reader, options),
            "group" => ReadConcrete<DfpGroupDto>(ref reader, options),
            "adjustment" => ReadConcrete<DfpAdjustmentDto>(ref reader, options),
            "liveFilter" => ReadConcrete<DfpLiveFilterDto>(ref reader, options),
            "fill" => ReadConcrete<DfpFillDto>(ref reader, options),
            "text" => ReadConcrete<DfpTextDto>(ref reader, options),
            "shape" => ReadConcrete<DfpShapeDto>(ref reader, options),
            "placed" => ReadConcrete<DfpPlacedDto>(ref reader, options),
            "linked" => ReadConcrete<DfpLinkedDto>(ref reader, options),
            _ => ReadUnknown(ref reader),
        };

    // Looks ahead on a copy of the reader, so a node is read from the manifest's own bytes: a copy of a node for each
    // group above it would grow with the size times the depth.
    private static string? KindOf(Utf8JsonReader node)
    {
        if (node.TokenType != JsonTokenType.StartObject)
            return null;
        while (node.Read() && node.TokenType == JsonTokenType.PropertyName)
        {
            bool isKind = node.ValueTextEquals(Discriminator);
            node.Read();
            if (isKind)
                return node.TokenType == JsonTokenType.String ? node.GetString() : null;
            node.Skip();
        }
        return null;
    }

    public override void Write(Utf8JsonWriter writer, DfpNodeDto value, JsonSerializerOptions options)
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

    private static T ReadConcrete<T>(ref Utf8JsonReader reader, JsonSerializerOptions options)
        where T : DfpNodeDto
    {
        T node = JsonSerializer.Deserialize(ref reader, options.GetTypeInfo<T>())!;
        // No DTO has a member for the discriminator, so it lands among the unknown fields, and the write would repeat it.
        if (node.Unknown is { } unknown && unknown.Remove(Discriminator) && unknown.Count == 0)
            node.Unknown = null;
        return node;
    }

    private static void WriteConcrete<T>(Utf8JsonWriter writer, T value, string kind, JsonSerializerOptions options)
        where T : DfpNodeDto
    {
        var typeInfo = options.GetTypeInfo<T>();
        var element = JsonSerializer.SerializeToElement(value, typeInfo);

        writer.WriteStartObject();
        writer.WriteString(Discriminator, kind);
        foreach (var prop in element.EnumerateObject())
            prop.WriteTo(writer);
        writer.WriteEndObject();
    }

    private static DfpUnknownDto ReadUnknown(ref Utf8JsonReader reader)
    {
        JsonElement root = JsonElement.ParseValue(ref reader);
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
        return new DfpUnknownDto { Id = id, Raw = root };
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
