using System.Collections;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Imaging.Formats.Dfp;

// Reads a document's JSON under the contexts it was written with, but refuses what they would hand on as a null the types
// deny: an explicit null, a missing constructor argument, a null list element. Each is a JsonException.
internal static class DfpJson
{
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> StrictOptions = [];
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> PayloadOptions = [];

    public static T Read<T>(ReadOnlySpan<byte> utf8, JsonTypeInfo<T> info)
        where T : class =>
        JsonSerializer.Deserialize(utf8, StrictOptions.GetValue(info.Options, Build).GetTypeInfo<T>()) ?? throw IsNull<T>();

    // A payload also has no number past the largest double: such a one reads as an infinity, which no pixel work expects
    // and the JSON writer refuses, so the document could not be saved again.
    public static T Read<T>(JsonElement element, JsonTypeInfo<T> info)
        where T : class =>
        element.Deserialize(PayloadOptions.GetValue(info.Options, BuildPayload).GetTypeInfo<T>()) ?? throw IsNull<T>();

    private static JsonException IsNull<T>() => new($"A {typeof(T).Name} is null.");

    private static JsonSerializerOptions Build(JsonSerializerOptions written) =>
        new(written)
        {
            RespectNullableAnnotations = true,
            TypeInfoResolver = written.TypeInfoResolver!.WithAddedModifier(RequireParts),
        };

    private static JsonSerializerOptions BuildPayload(JsonSerializerOptions written)
    {
        JsonSerializerOptions options = Build(written);
        options.Converters.Add(new FiniteDoubleConverter());
        options.Converters.Add(new FiniteSingleConverter());
        return options;
    }

    private static void RequireParts(JsonTypeInfo type)
    {
        if (type.Kind == JsonTypeInfoKind.Enumerable && type.ElementType is { IsValueType: false })
            type.OnDeserialized = static list => RefuseNullElements((IEnumerable)list);
        foreach (JsonPropertyInfo property in type.Properties)
        {
            if (
                !property.PropertyType.IsValueType
                && property.AssociatedParameter is { HasDefaultValue: false, IsNullable: false }
            )
                property.IsRequired = true;
        }
    }

    private static void RefuseNullElements(IEnumerable list)
    {
        foreach (object? element in list)
        {
            if (element is null)
                throw new JsonException("A list holds a null element.");
        }
    }

    private sealed class FiniteDoubleConverter : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            double value = reader.GetDouble();
            return double.IsFinite(value) ? value : throw new JsonException("A value is not a finite number.");
        }

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    private sealed class FiniteSingleConverter : JsonConverter<float>
    {
        public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            float value = reader.GetSingle();
            return float.IsFinite(value) ? value : throw new JsonException("A value is not a finite number.");
        }

        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }
}
