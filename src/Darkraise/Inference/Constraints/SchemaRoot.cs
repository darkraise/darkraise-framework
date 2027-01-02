using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Darkraise.Inference.Constraints;

/// <summary>A schema within another one.</summary>
/// <param name="Root">The whole, in which references are looked up.</param>
/// <param name="Schema">The part.</param>
/// <param name="Place">The path of the part, which begins with <c>#</c>.</param>
internal readonly record struct SchemaPart(SchemaRoot Root, JsonElement Schema, string Place);

/// <summary>A whole schema. It remembers where its references lead. Thread-safe.</summary>
/// <param name="schema">The schema, in which no object has two members of one name.</param>
internal sealed class SchemaRoot(JsonElement schema)
{
    private readonly ConcurrentDictionary<string, SchemaPart?> _targets = new(StringComparer.Ordinal);

    internal SchemaPart Whole => new(this, schema, "#");

    /// <summary>Finds the schema that a reference names.</summary>
    /// <param name="reference">The value of <c>$ref</c>.</param>
    /// <param name="target">What it names.</param>
    /// <param name="reason">Why there is none.</param>
    internal bool TryRefer(JsonElement reference, out SchemaPart target, out string reason)
    {
        (target, reason) = (Whole, "");
        string? path = reference.ValueKind == JsonValueKind.String ? reference.GetString() : null;
        if (path is null || !(path == "#" || path.StartsWith("#/", StringComparison.Ordinal)))
        {
            reason = $"is {reference.GetRawText()}; only a path within the schema such as #/$defs/name is supported";
            return false;
        }

        if (_targets.GetOrAdd(path, Find) is { } found)
        {
            target = found;
            return true;
        }

        reason = $"is {reference.GetRawText()}, which is not in the schema";
        return false;
    }

    private SchemaPart? Find(string path)
    {
        SchemaPart target = Whole;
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
                return null;
            target = new SchemaPart(this, next, JsonSchemaGrammar.Below(target.Place, name));
        }

        return target;
    }
}
