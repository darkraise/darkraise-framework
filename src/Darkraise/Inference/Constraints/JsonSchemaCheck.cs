using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Darkraise.Inference.Constraints;

/// <summary>
/// Tells whether a finished value fits a schema. Keywords that <see cref="JsonSchemaGrammar"/> does not know say nothing here. A value
/// that would take too long does not fit, because branches can name each other many times over.
/// </summary>
/// <param name="root">The whole schema, in which references are looked up.</param>
/// <param name="steps">How many pairs of a small value and a small schema are looked at; large ones count as several.</param>
internal sealed class JsonSchemaCheck(SchemaRoot root, int steps)
{
    private const int MaxDepth = 256;

    // Work is counted in bytes that are looked at. A pair costs some more, and so does an entry of a list; names are only passed.
    private const int PairCost = 64;
    private const int EntryCost = 8;
    private const int PassedBytes = 8;

    private long _work = (long)PairCost * steps;

    /// <param name="value">The value, whose texts can all be read.</param>
    /// <param name="schema">The schema.</param>
    internal bool Fits(JsonElement value, JsonElement schema) => Fits(value, schema, 0);

    private bool Fits(JsonElement value, JsonElement schema, int depth)
    {
        if (schema.ValueKind != JsonValueKind.Object)
            return schema.ValueKind != JsonValueKind.False;
        if (depth == MaxDepth || !Spend(PairCost + SizeOf(value) + SizeOf(schema) / PassedBytes))
            return false;
        string[] types = JsonSchemaGrammar.TypesIn(schema);
        if (types.Length > 0 && !Array.Exists(types, type => JsonSchemaGrammar.IsOf(value, type)))
            return false;
        foreach (JsonProperty keyword in schema.EnumerateObject())
        {
            if (!Keeps(value, keyword.Name, keyword.Value, depth + 1))
                return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Object => KeepsMembers(value, schema, depth + 1),
            // Limits are known for whole numbers alone.
            JsonValueKind.Number => types.Contains("number") || KeepsLimits(value, schema),
            _ => true,
        };
    }

    private bool Keeps(JsonElement value, string keyword, JsonElement rule, int depth)
    {
        switch (keyword)
        {
            case "$ref":
                return !root.TryRefer(rule, out SchemaPart target, out _) || Fits(value, target.Schema, depth);
            case "anyOf" or "oneOf" when rule.ValueKind == JsonValueKind.Array:
                foreach (JsonElement branch in rule.EnumerateArray())
                {
                    if (Fits(value, branch, depth))
                        return true;
                }

                return false;
            case "const":
                return JsonElement.DeepEquals(value, rule);
            case "enum" when rule.ValueKind == JsonValueKind.Array:
                foreach (JsonElement choice in rule.EnumerateArray())
                {
                    if (!Spend(EntryCost + SizeOf(value)))
                        return false;
                    if (JsonElement.DeepEquals(value, choice))
                        return true;
                }

                return false;
            case "items" when value.ValueKind == JsonValueKind.Array:
                foreach (JsonElement item in value.EnumerateArray())
                {
                    if (!Fits(item, rule, depth))
                        return false;
                }

                return true;
            case "minItems" when value.ValueKind == JsonValueKind.Array:
                return !IsCount(rule, out long fewest) || value.GetArrayLength() >= fewest;
            case "maxItems" when value.ValueKind == JsonValueKind.Array:
                return !IsCount(rule, out long most) || value.GetArrayLength() <= most;
            case "minLength" when value.ValueKind == JsonValueKind.String:
                return !IsCount(rule, out long shortest) || value.GetString()!.EnumerateRunes().LongCount() >= shortest;
            case "maxLength" when value.ValueKind == JsonValueKind.String:
                return !IsCount(rule, out long longest) || value.GetString()!.EnumerateRunes().LongCount() <= longest;
            case "format" when value.ValueKind == JsonValueKind.String && rule.ValueKind == JsonValueKind.String:
                return HasForm(value, rule.GetString()!);
            default:
                return true;
        }
    }

    private bool KeepsMembers(JsonElement value, JsonElement schema, int depth)
    {
        bool hasProperties =
            schema.TryGetProperty("properties", out JsonElement properties) && properties.ValueKind == JsonValueKind.Object;
        bool hasOthers = schema.TryGetProperty("additionalProperties", out JsonElement others);
        int propertiesCost = hasProperties ? SizeOf(properties) / PassedBytes : 0;
        foreach (JsonProperty member in value.EnumerateObject())
        {
            if (!Spend(EntryCost + propertiesCost))
                return false;
            bool isKnown =
                hasProperties && properties.TryGetProperty(member.Name, out JsonElement rule)
                    ? Fits(member.Value, rule, depth)
                    : !hasOthers || Fits(member.Value, others, depth);
            if (!isKnown)
                return false;
        }

        if (!schema.TryGetProperty("required", out JsonElement required) || required.ValueKind != JsonValueKind.Array)
            return true;
        foreach (JsonElement name in required.EnumerateArray())
        {
            if (!Spend(EntryCost + SizeOf(value)))
                return false;
            if (name.ValueKind == JsonValueKind.String && !value.TryGetProperty(name.GetString()!, out _))
                return false;
        }

        return true;
    }

    private bool Spend(int cost) => (_work -= cost) >= 0;

    private static int SizeOf(JsonElement element) => JsonMarshal.GetRawUtf8Value(element).Length;

    private static bool KeepsLimits(JsonElement value, JsonElement schema)
    {
        long floor = JsonSchemaGrammar.Round(value).Floor;
        if (
            schema.TryGetProperty("minimum", out JsonElement minimum)
            && minimum.ValueKind == JsonValueKind.Number
            && JsonSchemaGrammar.Round(minimum) is var least
            && floor < (least.IsWhole ? least.Floor : least.Floor + 1)
        )
            return false;
        return !schema.TryGetProperty("maximum", out JsonElement maximum)
            || maximum.ValueKind != JsonValueKind.Number
            || floor <= JsonSchemaGrammar.Round(maximum).Floor;
    }

    private static bool IsCount(JsonElement rule, out long count)
    {
        count = rule.ValueKind == JsonValueKind.Number ? JsonSchemaGrammar.Round(rule).Floor : -1;
        return count >= 0;
    }

    private static bool HasForm(JsonElement value, string name) =>
        name switch
        {
            "date" => DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, default, out _),
            "time" => TimeOnly.TryParseExact(
                value.GetString(),
                ["HH:mm:ss", "HH:mm:ss.FFFFFFF"],
                CultureInfo.InvariantCulture,
                default,
                out _
            ),
            "date-time" => value.TryGetDateTimeOffset(out _),
            "uuid" => value.TryGetGuid(out _),
            _ => true,
        };
}
