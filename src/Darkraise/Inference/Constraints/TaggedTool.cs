using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Darkraise.Inference.Constraints;

/// <summary>A tool that a model calls with each argument between tags of its own. Immutable.</summary>
internal sealed class TaggedTool
{
    private const string Opening = "<function=";
    private const string Closing = "</function>\n";
    private const string Parameter = "<parameter=";

    // All else at the root of a schema would say something about the arguments together.
    private static readonly string[] Known =
    [
        "type",
        "properties",
        "required",
        "additionalProperties",
        "$defs",
        "description",
        "title",
    ];

    // The default encoder writes other scripts as \uXXXX, which costs the model several tokens for each letter.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Dictionary<string, TaggedParameter> _parameters = new(StringComparer.Ordinal);

    /// <param name="tool">The tool.</param>
    /// <param name="rules">Get the rules of its parameters.</param>
    /// <param name="loose">Gets what the calls are not held to.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <exception cref="ArgumentException">
    /// A parameter has a name that cannot be written in a tag, a strict tool has a schema that cannot be held, or the grammar
    /// becomes too large.
    /// </exception>
    internal TaggedTool(ToolSchema tool, JsonRules rules, List<string> loose, CancellationToken cancellationToken)
    {
        foreach (JsonProperty member in tool.Schema.EnumerateObject())
        {
            if (!Known.Contains(member.Name))
                Report("The arguments", JsonSchemaGrammar.Refuse(Below("#", member.Name), "is a keyword that is not supported"));
        }

        JsonProperty[] properties = [];
        if (tool.Schema.TryGetProperty("properties", out JsonElement members))
        {
            if (members.ValueKind == JsonValueKind.Object)
                properties = [.. members.EnumerateObject()];
            else
                Report("The arguments", JsonSchemaGrammar.Refuse("#/properties", "is no object"));
        }

        HashSet<string> required = ReadRequired(properties);
        SchemaRoot root = new(tool.Schema);
        JsonSchemaGrammar schema = new(root, rules);
        int rest = Parameters = rules.AddRule();
        foreach (JsonProperty property in properties)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (property.Name.AsSpan().ContainsAny('>', '\n'))
                throw new ArgumentException(
                    $"The tool '{tool.Name}' has a parameter whose name holds '>' or a line break, which its model cannot write."
                );
            SchemaPart part = new(root, property.Value, Below("#/properties", property.Name));
            TaggedParameter value = new(part);
            if (value.Problem is { } problem)
                Report($"The argument '{property.Name}'", problem);
            _parameters.Add(property.Name, value);
            // At once, so that a grammar that becomes too large ends the work on a long list.
            rules.Place = part.Place;
            int rule = rest;
            rest = rules.AddRule();
            int written = value.Write(rules, schema);
            rules.Add(rule, [.. JsonRules.Literal($"{Parameter}{property.Name}>\n"), JsonRules.Of(written), JsonRules.Of(rest)]);
            if (!required.Contains(property.Name))
                rules.Add(rule, JsonRules.Of(rest));
        }

        rules.Add(rest);

        void Report(string what, ArgumentException problem)
        {
            if (tool.IsStrict)
                throw new ArgumentException($"The tool '{tool.Name}' is strict. {problem.Message}", problem);
            loose.Add($"{what} of the tool '{tool.Name}' cannot be held to the schema. {problem.Message}");
        }

        HashSet<string> ReadRequired(JsonProperty[] properties)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            if (!tool.Schema.TryGetProperty("required", out JsonElement list))
                return names;
            if (list.ValueKind != JsonValueKind.Array)
            {
                Report("The arguments", JsonSchemaGrammar.Refuse("#/required", "is no list"));
                return names;
            }

            foreach (JsonElement name in list.EnumerateArray())
            {
                if (name.ValueKind == JsonValueKind.String && Array.Exists(properties, p => name.ValueEquals(p.Name)))
                    names.Add(name.GetString()!);
                else
                    Report(
                        "The arguments",
                        JsonSchemaGrammar.Refuse("#/required", $"holds {name.GetRawText()}, which is not in 'properties'")
                    );
            }

            return names;
        }
    }

    /// <summary>The rule of the parameters in their order, of which those that are not required can be missing.</summary>
    internal int Parameters { get; }

    /// <summary>Adds the rule of a call.</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="tools">The rule of <see cref="NameOf"/> and the parameters, for each tool.</param>
    /// <returns>The rule of what stands between the marks.</returns>
    /// <exception cref="ArgumentException">The grammar becomes too large.</exception>
    internal static int WriteCall(JsonRules rules, int tools) =>
        // The arguments are a level of JSON.
        rules.Enclosed([.. JsonRules.Literal($"\n{Opening}"), JsonRules.Of(tools), .. JsonRules.Literal(Closing)]);

    /// <summary>What stands in a call between its beginning and the parameters.</summary>
    internal static string NameOf(ToolSchema tool) => $"{tool.Name}>\n";

    /// <summary>The name of the tool in a call that the grammar held.</summary>
    /// <param name="call">What stands between the marks. Becomes what is behind the name.</param>
    internal static string ReadName(ref ReadOnlySpan<byte> call)
    {
        call = call[(1 + Opening.Length)..];
        return TakeName(ref call);
    }

    /// <summary>The arguments of a call as a JSON object, in the order in which the model wrote them.</summary>
    /// <param name="parameters">What stands behind the name of the tool.</param>
    internal string Read(ReadOnlySpan<byte> parameters)
    {
        ReadOnlySpan<byte> end = TaggedParameter.EndInUtf8;
        ArrayBufferWriter<byte> json = new();
        using (Utf8JsonWriter writer = new(json, WriterOptions))
        {
            writer.WriteStartObject();
            // The line break behind a name can be the one before the end of an empty value, so it is still there.
            ReadOnlySpan<byte> rest = parameters[1..];
            while (rest.StartsWith("<parameter="u8))
            {
                rest = rest[Parameter.Length..];
                string name = TakeName(ref rest);
                int length = rest.IndexOf(end);
                writer.WritePropertyName(name);
                _parameters[name].Read(length == 0 ? [] : rest[1..length], writer);
                rest = rest[(length + end.Length)..];
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(json.WrittenSpan);
    }

    private static string TakeName(ref ReadOnlySpan<byte> text)
    {
        int length = text.IndexOf((byte)'>');
        string name = Encoding.UTF8.GetString(text[..length]);
        text = text[(length + 1)..];
        return name;
    }

    private static string Below(string place, string name) => JsonSchemaGrammar.Below(place, name);
}
