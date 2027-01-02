using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Inference.Constraints;

/// <summary>A schema within another one.</summary>
/// <param name="Root">The whole, in which references are looked up.</param>
/// <param name="Schema">The part.</param>
/// <param name="Place">The path of the part, which begins with <c>#</c>.</param>
internal readonly record struct SchemaPart(JsonElement Root, JsonElement Schema, string Place);

/// <summary>Writes a JSON Schema as a grammar. A keyword that it does not know is an error, because an ignored rule would look kept.</summary>
internal sealed class JsonSchemaGrammar
{
    // The keyword that says all about a value, when there is one.
    private static readonly string[] Deciding = ["$ref", "anyOf", "oneOf", "const", "enum"];

    private static readonly string[] Notes = ["$defs", "description", "title"];

    private static readonly string[] AllTypes = ["object", "array", "string", "integer", "number", "boolean", "null"];

    private static readonly Dictionary<string, string> TypesOfKeywords = new(StringComparer.Ordinal)
    {
        ["properties"] = "object",
        ["required"] = "object",
        ["additionalProperties"] = "object",
        ["items"] = "array",
        ["minItems"] = "array",
        ["maxItems"] = "array",
        ["minLength"] = "string",
        ["maxLength"] = "string",
        ["format"] = "string",
        ["minimum"] = "integer",
        ["maximum"] = "integer",
    };

    private readonly JsonElement _root;
    private readonly JsonRules _rules;
    private readonly Dictionary<string, int> _known = new(StringComparer.Ordinal);
    private readonly Queue<(int Rule, JsonElement Schema, string Place)> _open = new();

    private JsonSchemaGrammar(JsonElement root, JsonRules rules) => (_root, _rules) = (root, rules);

    /// <exception cref="ArgumentException">The schema is not supported, too large, or nothing fits it.</exception>
    internal static Grammar Create(JsonObject schema)
    {
        JsonElement root;
        try
        {
            root = JsonElement.Parse(schema.ToJsonString(), new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        // The second one is for half a pair of surrogates.
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new ArgumentException($"The JSON Schema cannot be read: {exception.Message}", exception);
        }

        return Create(root, Grammar.MaxLevels);
    }

    /// <param name="schema">The schema, in which no object has two members of one name.</param>
    /// <param name="levels">The levels that a text that fits may open.</param>
    /// <exception cref="ArgumentException">The schema is not supported, too large, or nothing fits it.</exception>
    internal static Grammar Create(JsonElement schema, int levels) => Create(new SchemaPart(schema, schema, "#"), levels);

    /// <param name="part">A schema, in which no object has two members of one name.</param>
    /// <param name="levels">The levels that a text that fits may open.</param>
    /// <exception cref="ArgumentException">The schema is not supported, too large, or nothing fits it.</exception>
    internal static Grammar Create(SchemaPart part, int levels)
    {
        JsonRules rules = new();
        Grammar grammar = Finish(rules, Write(part, rules));
        return grammar.Levels <= levels
            ? grammar
            : throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"No JSON of at most {levels} levels fits the schema at {part.Place}: it needs itself again and again."
                )
            );
    }

    /// <summary>Adds the rules of a schema to others.</summary>
    /// <returns>The rule of what fits the schema.</returns>
    /// <exception cref="ArgumentException">The schema is not supported, or the grammar becomes too large.</exception>
    internal static int Write(JsonElement schema, JsonRules rules) => Write(new SchemaPart(schema, schema, "#"), rules);

    /// <summary>Adds the rules of a part of a schema to others.</summary>
    /// <returns>The rule of what fits the part.</returns>
    /// <exception cref="ArgumentException">The schema is not supported, or the grammar becomes too large.</exception>
    internal static int Write(SchemaPart part, JsonRules rules) =>
        new JsonSchemaGrammar(part.Root, rules).Write(part.Schema, part.Place);

    /// <summary>The keyword that says all about a value; null when there is none.</summary>
    internal static string? DecidingIn(JsonElement schema) =>
        Array.Find(Deciding, keyword => schema.TryGetProperty(keyword, out _));

    /// <summary>The types that a schema names or, without them, has keywords for. None when it allows any.</summary>
    internal static string[] TypesIn(JsonElement schema)
    {
        if (!schema.TryGetProperty("type", out JsonElement type))
            return
            [
                .. schema.EnumerateObject().Select(m => TypesOfKeywords.GetValueOrDefault(m.Name)).OfType<string>().Distinct(),
            ];
        JsonElement[] names = type.ValueKind == JsonValueKind.Array ? [.. type.EnumerateArray()] : [type];
        return
        [
            .. AllTypes.Where(known =>
                Array.Exists(names, name => name.ValueKind == JsonValueKind.String && name.ValueEquals(known))
            ),
        ];
    }

    /// <summary>The grammar of any object or list.</summary>
    internal static Grammar CreateForAnything()
    {
        JsonRules rules = new();
        return Finish(rules, rules.Container);
    }

    private int Write(JsonElement schema, string place)
    {
        int root = RuleOf(schema, place);
        // A reference can lead back to a schema that is being written, so each waits for its turn.
        while (_open.TryDequeue(out (int Rule, JsonElement Schema, string Place) next))
        {
            _rules.Place = next.Place;
            Write(next.Rule, next.Schema, next.Place);
        }

        return root;
    }

    private static Grammar Finish(JsonRules rules, int value)
    {
        int root = rules.AddRule();
        rules.Add(root, JsonRules.Of(rules.Space), JsonRules.Of(value));
        return rules.Build(root);
    }

    private int RuleOf(JsonElement schema, string place)
    {
        if (schema.ValueKind == JsonValueKind.True)
            return _rules.Anything;
        if (schema.ValueKind != JsonValueKind.Object)
            throw Refuse(place, schema.ValueKind == JsonValueKind.False ? "allows nothing" : "is no schema");
        if (_known.TryGetValue(place, out int rule))
            return rule;
        rule = _rules.AddRule();
        _known.Add(place, rule);
        _open.Enqueue((rule, schema, place));
        return rule;
    }

    private void Write(int rule, JsonElement schema, string place)
    {
        string? deciding = DecidingIn(schema);
        foreach (JsonProperty member in schema.EnumerateObject())
        {
            string name = member.Name;
            if (!Deciding.Contains(name) && !Notes.Contains(name) && name != "type" && !TypesOfKeywords.ContainsKey(name))
                throw Refuse(Below(place, name), "is a keyword that is not supported");
            bool isBeside = name == deciding || Notes.Contains(name) || (name == "type" && deciding is "const" or "enum");
            if (deciding is not null && !isBeside)
                throw Refuse(Below(place, name), $"is not supported beside '{deciding}'");
        }

        switch (deciding)
        {
            case "$ref":
                Add(rule, Referred(schema, place));
                break;
            case "anyOf" or "oneOf":
                int index = 0;
                foreach (JsonElement branch in ListOf(schema, deciding, place))
                    Add(rule, RuleOf(branch, Below(Below(place, deciding), index++.ToString(CultureInfo.InvariantCulture))));
                break;
            case "const":
                WriteValues(rule, [schema.GetProperty("const")], schema, place, deciding);
                break;
            case "enum":
                WriteValues(rule, ListOf(schema, deciding, place), schema, place, deciding);
                break;
            default:
                WriteTypes(rule, schema, place);
                break;
        }
    }

    private void WriteValues(int rule, JsonElement[] values, JsonElement schema, string place, string keyword)
    {
        string[] types = schema.TryGetProperty("type", out _) ? TypesOf(schema, place) : [];
        JsonElement[] fitting = [.. values.Where(value => types.Length == 0 || Array.Exists(types, type => IsOf(value, type)))];
        if (fitting.Length == 0)
            throw Refuse(Below(place, keyword), "has no value of the type");
        foreach (JsonElement value in fitting)
            Add(rule, ValueRule(value));
    }

    private void WriteTypes(int rule, JsonElement schema, string place)
    {
        // A keyword for one type says nothing about the others. Without a type, the answer is held to those with a keyword.
        string[] types = schema.TryGetProperty("type", out _) ? TypesOf(schema, place) : TypesIn(schema);
        if (types.Length == 0)
            Add(rule, _rules.Anything);
        foreach (string type in types)
        {
            switch (type)
            {
                case "object":
                    Add(rule, ObjectRule(schema, place));
                    break;
                case "array":
                    (int min, int? max) = Counts(schema, place, "minItems", "maxItems");
                    int item = schema.TryGetProperty("items", out JsonElement items)
                        ? RuleOf(items, Below(place, "items"))
                        : _rules.Anything;
                    Add(rule, _rules.List(item, min, max));
                    break;
                case "string":
                    Add(rule, TextRule(schema, place));
                    break;
                case "integer":
                    Add(rule, WholeNumberRule(schema, place));
                    break;
                case "number":
                    foreach (string keyword in new[] { "minimum", "maximum" })
                    {
                        if (schema.TryGetProperty(keyword, out _))
                            throw Refuse(Below(place, keyword), "is supported for the type 'integer' alone");
                    }

                    Add(rule, _rules.Number);
                    break;
                default:
                    foreach (string literal in type == "null" ? ["null"] : new[] { "true", "false" })
                        _rules.Add(rule, JsonRules.Literal(literal));
                    break;
            }
        }
    }

    private int ObjectRule(JsonElement schema, string place)
    {
        List<JsonMember> members = [];
        HashSet<string> required = new(StringComparer.Ordinal);
        bool hasMembers = schema.TryGetProperty("properties", out JsonElement properties);
        if (hasMembers && properties.ValueKind != JsonValueKind.Object)
            throw Refuse(Below(place, "properties"), "is no object");
        if (schema.TryGetProperty("required", out JsonElement names))
        {
            string below = Below(place, "required");
            if (names.ValueKind != JsonValueKind.Array)
                throw Refuse(below, "is no list");
            foreach (JsonElement name in names.EnumerateArray())
            {
                if (name.ValueKind != JsonValueKind.String || !hasMembers || !properties.TryGetProperty(name.GetString()!, out _))
                    throw Refuse(below, $"holds {name.GetRawText()}, which is not in 'properties'");
                required.Add(name.GetString()!);
            }
        }

        if (hasMembers)
        {
            string below = Below(place, "properties");
            foreach (JsonProperty member in properties.EnumerateObject())
                members.Add(new(member.Name, RuleOf(member.Value, Below(below, member.Name)), required.Contains(member.Name)));
        }

        int? others = null;
        if (!schema.TryGetProperty("additionalProperties", out JsonElement additional))
            others = hasMembers ? null : _rules.Anything;
        else if (additional.ValueKind != JsonValueKind.False)
            others = RuleOf(additional, Below(place, "additionalProperties"));
        return _rules.Object(members, others);
    }

    private int TextRule(JsonElement schema, string place)
    {
        (int min, int? max) = Counts(schema, place, "minLength", "maxLength");
        if (!schema.TryGetProperty("format", out JsonElement format))
            return _rules.Text(min, max);
        string below = Below(place, "format");
        if (min > 0 || max is not null)
            throw Refuse(below, "is not supported beside 'minLength' or 'maxLength'");
        return format.ValueKind == JsonValueKind.String && _rules.Format(format.GetString()!) is { } rule
            ? rule
            : throw Refuse(below, $"is {format.GetRawText()}; date-time, date, time and uuid are supported");
    }

    private int WholeNumberRule(JsonElement schema, string place)
    {
        long min = -JsonRules.LargestWhole;
        long max = JsonRules.LargestWhole;
        if (Bound("minimum") is { } low)
            min = Math.Max(min, low.IsWhole ? low.Floor : low.Floor + 1);
        if (Bound("maximum") is { } high)
            max = Math.Min(max, high.Floor);
        return min <= max ? _rules.WholeNumber(min, max) : throw Refuse(place, "allows no whole number of at most 18 digits");

        (long Floor, bool IsWhole)? Bound(string keyword) =>
            !schema.TryGetProperty(keyword, out JsonElement bound) ? null
            : bound.ValueKind == JsonValueKind.Number ? Round(bound)
            : throw Refuse(Below(place, keyword), "is no number");
    }

    /// <summary>
    /// The largest whole number that is not above a number, and whether it is that number. No type of .NET holds every number of
    /// JSON, and a rounded one could be on the other side of a limit. One of more than 18 digits gives the next one behind
    /// <see cref="JsonRules.LargestWhole"/>.
    /// </summary>
    internal static (long Floor, bool IsWhole) Round(JsonElement number)
    {
        string text = number.GetRawText();
        bool isNegative = text[0] == '-';
        string[] parts = text[(isNegative ? 1 : 0)..].Split('e', 'E');
        int point = parts[0].IndexOf('.', StringComparison.Ordinal);
        string digits = parts[0].Replace(".", "", StringComparison.Ordinal);
        string significant = digits.TrimStart('0');
        long before = (point < 0 ? digits.Length : point) - (digits.Length - significant.Length);
        significant = significant.TrimEnd('0');
        if (significant.Length == 0)
            return (0, true);
        if (parts.Length == 2)
        {
            if (!long.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long exponent))
                exponent = parts[1][0] == '-' ? long.MinValue : long.MaxValue;
            before += Math.Clamp(exponent, int.MinValue, int.MaxValue);
        }

        bool isWhole = significant.Length <= before;
        long whole = JsonRules.LargestWhole + 1;
        if (before <= 0)
            whole = 0;
        else if (before < whole.ToString(CultureInfo.InvariantCulture).Length)
            whole = long.Parse(
                significant.PadRight((int)before, '0').AsSpan(0, (int)before),
                NumberStyles.None,
                CultureInfo.InvariantCulture
            );
        return (isNegative ? -whole - (isWhole ? 0 : 1) : whole, isWhole);
    }

    private static (int Min, int? Max) Counts(JsonElement schema, string place, string minimum, string maximum)
    {
        int min = Count(minimum) ?? 0;
        int? max = Count(maximum);
        return max is null || min <= max ? (min, max) : throw Refuse(Below(place, maximum), $"is less than '{minimum}'");

        int? Count(string keyword)
        {
            if (!schema.TryGetProperty(keyword, out JsonElement count))
                return null;
            return count.ValueKind == JsonValueKind.Number && Round(count) is { Floor: >= 0, IsWhole: true } number
                ? (int)Math.Min(number.Floor, int.MaxValue)
                : throw Refuse(Below(place, keyword), "is no count");
        }
    }

    /// <summary>Finds the schema that a reference names.</summary>
    /// <param name="root">The whole schema.</param>
    /// <param name="reference">The value of <c>$ref</c>.</param>
    /// <param name="target">What it names.</param>
    /// <param name="reason">Why there is none.</param>
    internal static bool TryRefer(JsonElement root, JsonElement reference, out SchemaPart target, out string reason)
    {
        target = new SchemaPart(root, root, "#");
        string? path = reference.ValueKind == JsonValueKind.String ? reference.GetString() : null;
        if (path is null || !(path == "#" || path.StartsWith("#/", StringComparison.Ordinal)))
        {
            reason = $"is {reference.GetRawText()}; only a path within the schema such as #/$defs/name is supported";
            return false;
        }

        reason = $"is {reference.GetRawText()}, which is not in the schema";
        foreach (string step in Uri.UnescapeDataString(path).Split('/').Skip(1))
        {
            string name = step.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            JsonElement next = target.Schema;
            bool isThere =
                next.ValueKind == JsonValueKind.Object
                    ? next.TryGetProperty(name, out next)
                    : next.ValueKind == JsonValueKind.Array
                        && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                        && index < next.GetArrayLength()
                        && (next = next[index]).ValueKind != JsonValueKind.Undefined;
            if (!isThere)
                return false;
            target = new SchemaPart(root, next, Below(target.Place, name));
        }

        return true;
    }

    /// <summary>The rule of the schema that a reference names.</summary>
    private int Referred(JsonElement schema, string place) =>
        TryRefer(_root, schema.GetProperty("$ref"), out SchemaPart target, out string reason)
            ? RuleOf(target.Schema, target.Place)
            : throw Refuse(Below(place, "$ref"), reason);

    /// <summary>The rule of one value, with any white space between its signs.</summary>
    private int ValueRule(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                JsonMember[] members =
                [
                    .. value.EnumerateObject().Select(member => new JsonMember(member.Name, ValueRule(member.Value), true)),
                ];
                return _rules.Object(members, null);
            case JsonValueKind.Array:
                return _rules.List([.. value.EnumerateArray().Select(ValueRule)]);
            default:
                int rule = _rules.AddRule();
                _rules.Add(
                    rule,
                    value.ValueKind == JsonValueKind.String
                        ? JsonRules.Quote(value.GetString()!)
                        : JsonRules.Literal(value.GetRawText())
                );
                return rule;
        }
    }

    private static string[] TypesOf(JsonElement schema, string place)
    {
        JsonElement[] names =
            schema.GetProperty("type").ValueKind == JsonValueKind.String
                ? [schema.GetProperty("type")]
                : ListOf(schema, "type", place);
        foreach (JsonElement name in names)
        {
            if (name.ValueKind != JsonValueKind.String || !AllTypes.Contains(name.GetString()))
                throw Refuse(Below(place, "type"), $"holds {name.GetRawText()}, which is no type");
        }

        return [.. names.Select(name => name.GetString()!).Distinct()];
    }

    private static JsonElement[] ListOf(JsonElement schema, string keyword, string place) =>
        schema.GetProperty(keyword) is { ValueKind: JsonValueKind.Array } list && list.GetArrayLength() > 0
            ? [.. list.EnumerateArray()]
            : throw Refuse(Below(place, keyword), "is no list with entries");

    internal static bool IsOf(JsonElement value, string type) =>
        type switch
        {
            "integer" => value.ValueKind == JsonValueKind.Number && Round(value).IsWhole,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => value.ValueKind.ToString().Equals(type, StringComparison.OrdinalIgnoreCase),
        };

    private void Add(int rule, int other) => _rules.Add(rule, JsonRules.Of(other));

    /// <summary>The path of a member of what has the path.</summary>
    internal static string Below(string place, string step) =>
        $"{place}/{step.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)}";

    internal static ArgumentException Refuse(string place, string reason) =>
        new($"The JSON Schema cannot be kept: {place} {reason}.");
}
