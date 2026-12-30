using System.Collections;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Imaging.Formats.Dfp;

// Reads a document's JSON under the contexts it was written with, but refuses what they would hand on as a null the types
// deny: an explicit null, a missing constructor argument, a null list element. Each is a JsonException.
internal static class DfpJson
{
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> StrictOptions = [];

    public static T Read<T>(ReadOnlySpan<byte> utf8, JsonTypeInfo<T> info)
        where T : class => JsonSerializer.Deserialize(utf8, Strict(info)) ?? throw IsNull<T>();

    public static T Read<T>(JsonElement element, JsonTypeInfo<T> info)
        where T : class => element.Deserialize(Strict(info)) ?? throw IsNull<T>();

    private static JsonException IsNull<T>() => new($"A {typeof(T).Name} is null.");

    private static JsonTypeInfo<T> Strict<T>(JsonTypeInfo<T> info) =>
        (JsonTypeInfo<T>)StrictOptions.GetValue(info.Options, Build).GetTypeInfo(typeof(T));

    private static JsonSerializerOptions Build(JsonSerializerOptions written) =>
        new(written)
        {
            RespectNullableAnnotations = true,
            TypeInfoResolver = written.TypeInfoResolver!.WithAddedModifier(RequireParts),
        };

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
}
