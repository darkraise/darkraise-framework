using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Tests.Llm.Schemas;

namespace Darkraise.Tests.Inference.Constraints;

/// <summary>Holds a finished value to a schema, by the words of the standard for the keywords that are supported.</summary>
internal static class SchemaCheck
{
    public static bool Fits(JsonElement value, JsonElement schema, JsonElement root)
    {
        if (schema.ValueKind == JsonValueKind.True)
            return true;
        foreach (JsonProperty rule in schema.EnumerateObject())
        {
            if (!Keeps(value, rule.Name, rule.Value, schema, root))
                return false;
        }

        return true;
    }

    private static bool Keeps(JsonElement value, string keyword, JsonElement rule, JsonElement schema, JsonElement root)
    {
        bool isText = value.ValueKind == JsonValueKind.String;
        bool isList = value.ValueKind == JsonValueKind.Array;
        bool isObject = value.ValueKind == JsonValueKind.Object;
        int characters = isText ? value.GetString()!.EnumerateRunes().Count() : 0;
        switch (keyword)
        {
            case "type":
                return rule.ValueKind == JsonValueKind.String
                    ? IsOf(value, rule.GetString()!)
                    : rule.EnumerateArray().Any(type => IsOf(value, type.GetString()!));
            case "properties":
                return !isObject
                    || rule.EnumerateObject()
                        .All(p => !value.TryGetProperty(p.Name, out JsonElement member) || Fits(member, p.Value, root));
            case "required":
                return !isObject || rule.EnumerateArray().All(name => value.TryGetProperty(name.GetString()!, out _));
            case "additionalProperties":
                return !isObject
                    || value
                        .EnumerateObject()
                        .Where(p =>
                            !schema.TryGetProperty("properties", out JsonElement known) || !known.TryGetProperty(p.Name, out _)
                        )
                        .All(p => rule.ValueKind != JsonValueKind.False && Fits(p.Value, rule, root));
            case "items":
                return !isList || value.EnumerateArray().All(item => Fits(item, rule, root));
            case "minItems":
                return !isList || value.GetArrayLength() >= rule.GetInt32();
            case "maxItems":
                return !isList || value.GetArrayLength() <= rule.GetInt32();
            case "minLength":
                return characters >= rule.GetInt32() || !isText;
            case "maxLength":
                return characters <= rule.GetInt32();
            case "minimum":
                return value.ValueKind != JsonValueKind.Number || value.GetDecimal() >= rule.GetDecimal();
            case "maximum":
                return value.ValueKind != JsonValueKind.Number || value.GetDecimal() <= rule.GetDecimal();
            case "const":
                return JsonElement.DeepEquals(value, rule);
            case "enum":
                return rule.EnumerateArray().Any(choice => JsonElement.DeepEquals(value, choice));
            case "anyOf" or "oneOf":
                return rule.EnumerateArray().Any(branch => Fits(value, branch, root));
            case "$ref":
                JsonElement target = root;
                foreach (string step in rule.GetString()!.Split('/').Skip(1))
                    target = target.GetProperty(step);
                return Fits(value, target, root);
            case "format":
                return !isText || HasForm(value, rule.GetString()!);
            case "$defs" or "title" or "description":
                return true;
            default:
                throw new ArgumentException($"The check does not know '{keyword}'.");
        }
    }

    private static bool HasForm(JsonElement value, string name) =>
        name switch
        {
            "date" => DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, default, out _),
            "time" => IsReadAsTime(value),
            "date-time" => value.TryGetDateTimeOffset(out _),
            _ => value.TryGetGuid(out _),
        };

    // What a typed answer does with the text, which is stricter than TimeOnly.Parse.
    private static bool IsReadAsTime(JsonElement value)
    {
        try
        {
            value.Deserialize((JsonTypeInfo<TimeOnly>)SchemaJson.Default.GetTypeInfo(typeof(TimeOnly))!);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsOf(JsonElement value, string type) =>
        type switch
        {
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => value.ValueKind.ToString().Equals(type, StringComparison.OrdinalIgnoreCase),
        };
}
