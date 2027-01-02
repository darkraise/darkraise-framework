using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Llm.Schemas;

/// <summary>Makes the JSON Schema of a type, in the form that all providers accept, and holds JSON of a model to it.</summary>
internal static class JsonSchemas
{
    // The member that holds a value whose own schema has no object at its root.
    private const string WrapperName = "result";

    private static readonly ConditionalWeakTable<JsonTypeInfo, Shape> Shapes = new();
    private static readonly JsonSchemaExporterOptions ExporterOptions = new() { TreatNullObliviousAsNonNullable = true };

    /// <summary>Gets the closed schema of a type. A type that is no object is wrapped into one with the member <c>result</c>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>A copy that belongs to the caller.</returns>
    /// <exception cref="ArgumentException">Providers take no schema of the type.</exception>
    internal static JsonObject For(JsonTypeInfo type) => (JsonObject)Shapes.GetValue(type, CreateShape).Schema.DeepClone();

    /// <summary>Finds the first place where a value differs from a schema that <see cref="For"/> made.</summary>
    /// <param name="value">The value.</param>
    /// <param name="schema">The schema. Only what this class writes is known.</param>
    /// <returns>The place and what is wrong there, such as <c>$[1].Right is missing</c>, or null when the value fits.</returns>
    internal static string? FindMismatch(JsonElement value, JsonObject schema) =>
        Mismatch(value, schema, tellsCase: false) is { } mismatch ? $"${mismatch}" : null;

    /// <summary>Checks JSON of a model against the schema of a type and reads it.</summary>
    /// <param name="json">The JSON, from <see cref="JsonText"/>. The wrapper around a value may be missing.</param>
    /// <param name="type">The type.</param>
    /// <param name="value">The value, or the type's default.</param>
    /// <returns>What does not fit, or null.</returns>
    internal static string? Read<T>(JsonElement json, JsonTypeInfo<T> type, out T? value)
    {
        value = default;
        var (schema, isWrapped) = Shapes.GetValue(type, CreateShape);
        var root = "$";
        if (isWrapped)
        {
            schema = (JsonObject)schema["properties"]![WrapperName]!;
            if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty(WrapperName, out var wrapped))
            {
                json = wrapped;
                root = $"$.{WrapperName}";
            }
        }
        if (Mismatch(json, schema, !type.Options.PropertyNameCaseInsensitive) is { } mismatch)
            return root + mismatch;

        var node = ToNode(json);
        AddMissingNulls(node, schema);
        try
        {
            value = node.Deserialize(type);
            return null;
        }
        catch (Exception exception)
        {
            // Constructors and setters of the caller's type run here too, and may refuse what a model wrote with any exception.
            return exception.Message;
        }
    }

    private static Shape CreateShape(JsonTypeInfo type)
    {
        var schema = Close(type.GetJsonSchemaAsNode(ExporterOptions), type, type.Type.Name, []);
        return IsType(schema, "object") ? new Shape(schema, IsWrapped: false) : new Shape(Object([(WrapperName, schema)]), true);
    }

    // The open nodes are those that hold this one, from the root on.
    private static JsonObject Close(JsonNode? exported, JsonTypeInfo type, string place, List<JsonObject> open)
    {
        if (exported is not JsonObject node)
            throw Unfit(place, "it can be any JSON, or a converter reads it that gives no schema");
        // The exporter writes the second and every later place of a type as a reference to the first, also when nothing is recursive.
        if (node["$ref"] is JsonValue pointer)
            node = Resolve(open[0], pointer.GetValue<string>());
        if (open.Contains(node))
            throw Unfit(place, "it is recursive");
        open.Add(node);
        var schema = CloseNode(node, type, place, open);
        open.RemoveAt(open.Count - 1);
        return schema;
    }

    // A JSON pointer in a fragment, such as #/properties/Items/items.
    private static JsonObject Resolve(JsonObject root, string pointer)
    {
        JsonNode node = root;
        foreach (var step in pointer.Split('/').Skip(1).Select(step => step.Replace("~1", "/").Replace("~0", "~")))
            node = (node is JsonArray list ? list[int.Parse(step, CultureInfo.InvariantCulture)] : node[step])!;
        return (JsonObject)node;
    }

    private static JsonObject CloseNode(JsonObject node, JsonTypeInfo type, string place, List<JsonObject> open)
    {
        var isNullable = MayBeNull(node);
        if (Nullable.GetUnderlyingType(type.Type) is { } underlying)
        {
            isNullable = true;
            type = type.Options.GetTypeInfo(underlying);
        }
        if (type.PolymorphismOptions is not null)
            throw Unfit(place, "it is polymorphic");
        if (type.Kind == JsonTypeInfoKind.Dictionary)
            throw Unfit(place, "it is a dictionary, and a schema has to name every member");

        if (type.Kind == JsonTypeInfoKind.Object)
            return OrNull(CloseObject(node, type, place, open), isNullable);
        if (type.Kind == JsonTypeInfoKind.Enumerable)
        {
            var items = Close(node["items"], type.Options.GetTypeInfo(type.ElementType!), $"{place}[]", open);
            return OrNull(new JsonObject { ["type"] = "array", ["items"] = items }, isNullable);
        }
        if (type.Type.IsEnum && type.Type.IsDefined(typeof(FlagsAttribute), inherit: false))
            throw Unfit(place, "it is an enum of flags, and a schema can list its names but not their combinations");
        if (node["enum"] is JsonArray names)
        {
            var values = new JsonArray([.. Texts(names).Select(name => JsonValue.Create(name))]);
            return OrNull(new JsonObject { ["type"] = "string", ["enum"] = values }, isNullable);
        }
        return CloseScalar(node, type, place, isNullable);
    }

    private static JsonObject CloseObject(JsonObject node, JsonTypeInfo type, string place, List<JsonObject> open)
    {
        var canBeMade =
            type.CreateObject is not null
            || type.Type.IsValueType
            || type.Properties.Any(property => property.AssociatedParameter is not null);
        if (!canBeMade)
            throw Unfit(place, "it is abstract or has no public constructor, so no answer can be read into it");

        var exported = node["properties"] as JsonObject ?? [];
        var members = new List<(string, JsonObject)>();
        foreach (var property in type.Properties)
        {
            if (!exported.TryGetPropertyValue(property.Name, out var member))
                continue;
            var memberPlace = $"{place}.{property.Name}";
            var memberType = type.Options.GetTypeInfo(property.PropertyType);
            if (!CanBeFilled(property, memberType, type, memberPlace))
                continue;
            var schema = Close(member, memberType, memberPlace, open);
            // Items can be added to a list without a setter, but null cannot take its place.
            if (property is { Set: null, AssociatedParameter: null } && schema["anyOf"] is JsonArray branches)
                schema = (JsonObject)branches[0]!.DeepClone();
            if ((Describe(property.AttributeProvider) ?? Describe(property.AssociatedParameter?.AttributeProvider)) is { } text)
                schema["description"] = text;
            members.Add((property.Name, schema));
        }
        if (members.Count == 0 && exported.Count > 0)
            throw Unfit(place, "none of its members can be set, so an answer would always be empty");
        if (members.Count == 0 && typeof(ITuple).IsAssignableFrom(type.Type))
            throw Unfit(place, "it is a tuple, whose fields are not part of its JSON; use a record");
        return Object(members);
    }

    private static bool CanBeFilled(JsonPropertyInfo property, JsonTypeInfo type, JsonTypeInfo owner, string place)
    {
        if (property.Set is not null || property.AssociatedParameter is not null)
            return true;
        if (!IsFillable(type))
            return false;
        var handling = property.ObjectCreationHandling
            ?? owner.PreferredPropertyObjectCreationHandling
            ?? owner.Options.PreferredObjectCreationHandling;
        if (handling == JsonObjectCreationHandling.Populate)
            return true;
        throw Unfit(
            place,
            "it is a list without a setter, which an answer would leave empty; give it a setter or an 'init', or leave it out with "
                + "[JsonIgnore]"
        );
    }

    // A list that the program could add to, unlike one that is only read.
    private static bool IsFillable(JsonTypeInfo type) =>
        type is { Kind: JsonTypeInfoKind.Enumerable, Type.IsArray: false }
        && (
            type.CreateObject is not null
            || (
                type.Type.IsGenericType
                && type.Type.GetGenericTypeDefinition() is var form
                && (form == typeof(IList<>) || form == typeof(ICollection<>) || form == typeof(ISet<>))
            )
        );

    private static JsonObject CloseScalar(JsonObject node, JsonTypeInfo type, string place, bool isNullable)
    {
        // Numbers that may also be read from text, and those with names such as NaN, are exported as a choice of forms.
        var form = node["anyOf"] is JsonArray forms ? (JsonObject)forms[0]! : node;
        string[] names = [.. Types(form).Where(name => name != "null")];
        var name = names.FirstOrDefault(name => name is "integer" or "number") ?? names.FirstOrDefault();
        if (name is null or "object" or "array")
            throw Unfit(place, "it can be any JSON");
        if (type.Type.IsEnum && name != "string")
            throw Unfit(
                place,
                "it is an enum that is written as a number, which tells a model nothing; set UseStringEnumConverter in the "
                    + "JsonSourceGenerationOptions of its context"
            );

        var schema = new JsonObject { ["type"] = isNullable ? new JsonArray(name, "null") : name };
        if (node["format"] is JsonValue format && format.GetValue<string>() is "date-time" or "date" or "time" or "uuid")
            schema["format"] = format.DeepClone();
        return schema;
    }

    private static JsonObject Object(IReadOnlyList<(string Name, JsonObject Schema)> members)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var (name, schema) in members)
        {
            properties.Add(name, schema);
            required.Add((JsonNode)name);
        }
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required,
            ["additionalProperties"] = false,
        };
    }

    private static JsonObject OrNull(JsonObject schema, bool isNullable) =>
        isNullable ? new JsonObject { ["anyOf"] = new JsonArray(schema, new JsonObject { ["type"] = "null" }) } : schema;

    private static string? Describe(ICustomAttributeProvider? attributes) =>
        attributes
            ?.GetCustomAttributes(typeof(DescriptionAttribute), inherit: true)
            .OfType<DescriptionAttribute>()
            .FirstOrDefault()
            ?.Description;

    private static ArgumentException Unfit(string place, string reason) =>
        new($"{place} has no JSON Schema that providers take: {reason}.");

    // To tell the case is to name a member that may be null and that stands there in another case, because the type would not read it.
    private static string? Mismatch(JsonElement value, JsonObject schema, bool tellsCase)
    {
        if (schema["anyOf"] is JsonArray branches)
        {
            string? first = null;
            foreach (var branch in branches)
            {
                if (Mismatch(value, (JsonObject)branch!, tellsCase) is not { } mismatch)
                    return null;
                first ??= mismatch;
            }
            return first;
        }

        string[] types = [.. Types(schema)];
        if (!types.Any(type => IsOfType(value, type)))
            return $" is of type {NameOf(value.ValueKind)}, not {string.Join(" or ", types)}";
        switch (value.ValueKind)
        {
            case JsonValueKind.String when schema["enum"] is JsonArray names:
                return Texts(names).Contains(value.GetString()) ? null : $" is none of {string.Join(", ", Texts(names))}";

            case JsonValueKind.Array when schema["items"] is JsonObject items:
                var index = 0;
                foreach (var item in value.EnumerateArray())
                {
                    if (Mismatch(item, items, tellsCase) is { } mismatch)
                        return string.Create(CultureInfo.InvariantCulture, $"[{index}]{mismatch}");
                    index++;
                }
                return null;

            case JsonValueKind.Object when schema["properties"] is JsonObject properties:
                foreach (var (name, member) in properties)
                {
                    var mismatch =
                        value.TryGetProperty(name, out var actual) ? Mismatch(actual, (JsonObject)member!, tellsCase)
                        : !MayBeNull((JsonObject)member!) ? " is missing"
                        : tellsCase && InAnotherCase(value, name, properties) is { } other
                            ? $" is missing; the answer has '{other}'"
                        : null;
                    if (mismatch is not null)
                        return $".{name}{mismatch}";
                }
                return null;

            default:
                return null;
        }
    }

    private static string? InAnotherCase(JsonElement value, string name, JsonObject properties)
    {
        foreach (var member in value.EnumerateObject())
        {
            if (member.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && !properties.ContainsKey(member.Name))
                return member.Name;
        }
        return null;
    }

    // The deserializer refuses an object without a member that is `required` in C#, even when the member may be null.
    private static void AddMissingNulls(JsonNode? value, JsonObject schema)
    {
        if (schema["anyOf"] is JsonArray branches)
            schema = (JsonObject)branches[0]!;
        if (value is JsonArray items && schema["items"] is JsonObject itemSchema)
        {
            foreach (var item in items)
                AddMissingNulls(item, itemSchema);
        }
        else if (value is JsonObject members && schema["properties"] is JsonObject properties)
        {
            foreach (var (name, member) in properties)
            {
                if (members.TryGetPropertyValue(name, out var actual))
                    AddMissingNulls(actual, (JsonObject)member!);
                // One in another case is left to the deserializer, which may be told to take it.
                else if (!members.Any(other => other.Key.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    members.Add(name, null);
            }
        }
    }

    private static JsonNode? ToNode(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Object => JsonObject.Create(element),
            JsonValueKind.Array => JsonArray.Create(element),
            JsonValueKind.Null => null,
            _ => JsonValue.Create(element),
        };

    private static bool IsOfType(JsonElement value, string type) =>
        type switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "number" => value.ValueKind == JsonValueKind.Number,
            "integer" => value.ValueKind == JsonValueKind.Number && value.GetRawText().AsSpan().IndexOfAny('.', 'e', 'E') < 0,
            _ => value.ValueKind == JsonValueKind.Null,
        };

    private static string NameOf(JsonValueKind kind) =>
        kind switch
        {
            JsonValueKind.True or JsonValueKind.False => "boolean",
            _ => kind.ToString().ToLowerInvariant(),
        };

    private static bool MayBeNull(JsonObject schema) =>
        schema["anyOf"] is JsonArray branches ? branches.Any(branch => MayBeNull((JsonObject)branch!))
        : schema["enum"] is JsonArray names ? names.Contains(null)
        : Types(schema).Contains("null");

    private static bool IsType(JsonObject schema, string type) => Types(schema).SequenceEqual([type]);

    private static IEnumerable<string> Types(JsonObject schema) =>
        schema["type"] switch
        {
            JsonArray names => Texts(names),
            JsonValue name => [name.GetValue<string>()],
            _ => [],
        };

    private static IEnumerable<string> Texts(JsonArray values) =>
        values.OfType<JsonValue>().Select(value => value.GetValue<string>());

    private sealed record Shape(JsonObject Schema, bool IsWrapped);
}
