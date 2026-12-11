using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Serialization;

internal static class JsonResolution
{
    private static readonly object NoResolver = new();
    private static readonly ConditionalWeakTable<
        JsonSerializerOptions,
        ConditionalWeakTable<object, JsonSerializerOptions?[]>
    > Cache = new();

    public static JsonSerializerOptions Create(
        JsonSerializerOptions template,
        IJsonTypeInfoResolver? resolver,
        bool enumsAsStrings = false
    ) => Create(template, resolver, enumsAsStrings, JsonSerializer.IsReflectionEnabledByDefault);

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "The reflection resolver/converter are only constructed when JsonSerializer.IsReflectionEnabledByDefault is true; "
            + "AOT/trimmed builds disable it and supply a source-generated TypeInfoResolver instead."
    )]
    [UnconditionalSuppressMessage(
        "AOT",
        "IL3050:RequiresDynamicCode",
        Justification = "The reflection resolver/converter are only constructed when JsonSerializer.IsReflectionEnabledByDefault is true; "
            + "AOT/trimmed builds disable it and supply a source-generated TypeInfoResolver instead."
    )]
    internal static JsonSerializerOptions Create(
        JsonSerializerOptions template,
        IJsonTypeInfoResolver? resolver,
        bool enumsAsStrings,
        bool reflectionEnabled
    )
    {
        ArgumentNullException.ThrowIfNull(template);

        var slots = Cache
            .GetValue(template, static _ => new ConditionalWeakTable<object, JsonSerializerOptions?[]>())
            .GetValue(resolver ?? NoResolver, static _ => new JsonSerializerOptions?[4]);
        var slot = (enumsAsStrings ? 2 : 0) + (reflectionEnabled ? 1 : 0);

        lock (slots)
        {
            if (slots[slot] is { } cached)
            {
                return cached;
            }

            var chain = new List<IJsonTypeInfoResolver>(3);
            if (resolver is not null)
            {
                chain.Add(resolver);
            }

            if (template.TypeInfoResolver is { } own)
            {
                chain.Add(own);
            }

            if (reflectionEnabled)
            {
                chain.Add(new DefaultJsonTypeInfoResolver());
            }

            var options = new JsonSerializerOptions(template) { TypeInfoResolver = JsonTypeInfoResolver.Combine([.. chain]) };
            if (reflectionEnabled && enumsAsStrings)
            {
                options.Converters.Add(new JsonStringEnumConverter());
            }

            options.MakeReadOnly();
            slots[slot] = options;
            return options;
        }
    }

    public static JsonTypeInfo<T> For<T>(JsonSerializerOptions options) => (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
}
