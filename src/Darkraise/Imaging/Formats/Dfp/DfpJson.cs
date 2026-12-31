using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Formats.Dfp;

// Reads a document's JSON under the contexts it was written with, but refuses what they would hand on as a null the types
// deny: an explicit null, a missing constructor argument, a null list element. Each is a JsonException.
internal static class DfpJson
{
    // The manifest, its root and a layer in the innermost group take two levels each, and so does each group between them. The
    // rest is for what a layer holds, so that no layer fits in one group and not in another.
    public const int MaxDepth = 2 * (DocumentLimits.MaxGroupDepth + 2) + 32;

    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> StrictOptions = [];
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> PayloadOptions = [];

    public static T Read<T>(ReadOnlySpan<byte> utf8, JsonTypeInfo<T> info)
        where T : class =>
        JsonSerializer.Deserialize(WithoutLoneSurrogates(utf8), StrictOptions.GetValue(info.Options, Build).GetTypeInfo<T>())
        ?? throw IsNull<T>();

    // A payload also has no number past the largest double: such a one reads as an infinity, which no pixel work expects
    // and the JSON writer refuses, so the document could not be saved again.
    public static T Read<T>(JsonElement element, JsonTypeInfo<T> info)
        where T : class =>
        element.Deserialize(PayloadOptions.GetValue(info.Options, BuildPayload).GetTypeInfo<T>()) ?? throw IsNull<T>();

    // An escape that is half a character is valid JSON and no text. A field that is only kept would be read with one and could
    // not be written again, so it becomes what the writer makes of half a character.
    private static ReadOnlySpan<byte> WithoutLoneSurrogates(ReadOnlySpan<byte> utf8)
    {
        const int Length = 6;
        byte[]? copy = null;
        for (int at = 0; at < utf8.Length; )
        {
            int next = utf8[at..].IndexOf((byte)'\\');
            if (next < 0)
                break;
            at += next;
            if (!TryReadEscape(utf8[at..], out char first))
            {
                at += 2;
                continue;
            }
            if (
                char.IsHighSurrogate(first)
                && TryReadEscape(utf8[(at + Length)..], out char second)
                && char.IsLowSurrogate(second)
            )
            {
                at += 2 * Length;
                continue;
            }
            if (char.IsSurrogate(first))
            {
                copy ??= utf8.ToArray();
                @"\ufffd"u8.CopyTo(copy.AsSpan(at));
            }
            at += Length;
        }
        return copy ?? utf8;
    }

    private static bool TryReadEscape(ReadOnlySpan<byte> utf8, out char value)
    {
        value = default;
        if (
            utf8.Length < 6
            || !utf8.StartsWith(@"\u"u8)
            || !ushort.TryParse(utf8[2..6], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort code)
        )
            return false;
        value = (char)code;
        return true;
    }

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
