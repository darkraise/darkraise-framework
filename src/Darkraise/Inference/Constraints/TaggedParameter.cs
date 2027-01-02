using System.Text;
using System.Text.Json;

namespace Darkraise.Inference.Constraints;

/// <summary>
/// An argument that a model writes between tags. A text stands there without quotes, so its schema decides how it is read. Immutable.
/// </summary>
internal sealed class TaggedParameter
{
    /// <summary>What stands behind a value.</summary>
    internal const string End = "\n</parameter>\n";

    internal static ReadOnlySpan<byte> EndInUtf8 => "\n</parameter>\n"u8;

    // The arguments are an object, which is a level itself.
    private const int MaxLevels = Grammar.MaxLevels - 1;
    private const int LeastSteps = 10_000;
    private const int StepsPerByte = 64;

    private static readonly JsonElement Null = JsonElement.Parse("null");
    private static readonly JsonElement True = JsonElement.Parse("true");
    private static readonly JsonElement False = JsonElement.Parse("false");

    private readonly SchemaPart _part;
    private readonly HashSet<string> _texts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _formats = new(StringComparer.Ordinal);
    private readonly bool _isNullable;
    private bool _takesAnyText;
    private bool _takesOthers;

    /// <param name="part">The schema of the value.</param>
    internal TaggedParameter(SchemaPart part)
    {
        _part = part;
        ArgumentException? problem = FindForms();
        _isNullable = Fits(Null, 0);
        Problem = FindProblem() ?? problem;
    }

    /// <summary>Why the value cannot be held to its schema; null when it can. Without it any text may come.</summary>
    internal ArgumentException? Problem { get; }

    private bool IsText => Problem is not null || _takesAnyText;

    private bool IsJson => !IsText && _texts.Count + _formats.Count == 0;

    /// <summary>Adds the rule of the value and what stands behind it.</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="schema">Adds the parts of the schema to them.</param>
    /// <exception cref="ArgumentException">The grammar becomes too large.</exception>
    internal int Write(JsonRules rules, JsonSchemaGrammar schema)
    {
        // The line break before the value can be the one before the end, because models write an empty text so too.
        if (IsText)
            return rules.TextUpTo(End, known: 1);
        if (IsJson)
        {
            int rule = rules.AddRule();
            rules.Add(rule, [JsonRules.Of(schema.Write(_part.Schema, _part.Place)), .. JsonRules.Literal(End)]);
            return rule;
        }

        // Each with its length, because a text can hold any sign.
        string choices = string.Concat(_texts.Concat(_formats).Select(text => $"{text.Length} {text}"));
        return rules.Shared($"{_texts.Count} texts {_isNullable} {choices}", rule => WriteChoices(rule, rules));
    }

    private void WriteChoices(int rule, JsonRules rules)
    {
        foreach (string text in _texts)
            rules.Add(rule, JsonRules.Literal(text + End));
        if (_texts.Contains(""))
            rules.Add(rule, JsonRules.Literal(End[1..]));
        foreach (string format in _formats)
            rules.Add(rule, [.. rules.PlainFormat(format)!, .. JsonRules.Literal(End)]);
        if (!_isNullable)
            return;
        foreach (string text in new[] { "null", "None" })
            rules.Add(rule, JsonRules.Literal(text + End));
    }

    /// <summary>Writes the value as JSON.</summary>
    /// <param name="text">The value as the model wrote it, in UTF-8.</param>
    /// <param name="writer">Gets the value.</param>
    internal void Read(ReadOnlySpan<byte> text, Utf8JsonWriter writer)
    {
        if (IsJson)
        {
            writer.WriteRawValue(text, skipInputValidation: true);
            return;
        }

        if (!IsListed(text))
        {
            if (_isNullable && (text.SequenceEqual("null"u8) || text.SequenceEqual("None"u8)))
            {
                writer.WriteNullValue();
                return;
            }

            if (_takesOthers && ReadOther(text) is { } other)
            {
                // Numbers keep their spelling.
                writer.WriteRawValue(other.GetRawText(), skipInputValidation: true);
                return;
            }
        }

        writer.WriteStringValue(text);
    }

    private bool IsListed(ReadOnlySpan<byte> text)
    {
        foreach (string listed in _texts)
        {
            if (Encoding.UTF8.GetByteCount(listed) == text.Length && text.SequenceEqual(Encoding.UTF8.GetBytes(listed)))
                return true;
        }

        return false;
    }

    /// <summary>The value when it is of another type than text and fits the schema; else null.</summary>
    private JsonElement? ReadOther(ReadOnlySpan<byte> text)
    {
        JsonElement value;
        if (text.SequenceEqual("True"u8))
            value = True;
        else if (text.SequenceEqual("False"u8))
            value = False;
        else
        {
            try
            {
                value = JsonElement.Parse(text, new JsonDocumentOptions { MaxDepth = MaxLevels });
            }
            catch (JsonException)
            {
                return null;
            }
        }

        return value.ValueKind != JsonValueKind.String && IsReadable(value) && Fits(value, text.Length) ? value : null;
    }

    private bool Fits(JsonElement value, int length) =>
        new JsonSchemaCheck(_part.Root, (int)Math.Min(LeastSteps + (long)StepsPerByte * length, int.MaxValue)).Fits(
            value,
            _part.Schema
        );

    /// <summary>Whether no text in a value has half a pair of surrogates, which JSON can spell.</summary>
    private static bool IsReadable(JsonElement value)
    {
        try
        {
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() is not null,
                JsonValueKind.Array => value.EnumerateArray().All(IsReadable),
                JsonValueKind.Object => value.EnumerateObject().All(m => m.Name is not null && IsReadable(m.Value)),
                _ => true,
            };
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Notes what the value can be, through references, branches and lists of types.</summary>
    /// <returns>What a text without quotes cannot be held to, or null.</returns>
    private ArgumentException? FindForms()
    {
        ArgumentException? problem = null;
        HashSet<string> known = new(StringComparer.Ordinal);
        Stack<SchemaPart> open = new([_part]);
        while (open.TryPop(out SchemaPart part))
        {
            (_, JsonElement schema, string place) = part;
            if (schema.ValueKind == JsonValueKind.False || !known.Add(place))
                continue;
            string? deciding = schema.ValueKind == JsonValueKind.Object ? JsonSchemaGrammar.DecidingIn(schema) : null;
            string[] types = schema.ValueKind == JsonValueKind.Object ? JsonSchemaGrammar.TypesIn(schema) : [];
            JsonElement rule = deciding is null ? default : schema.GetProperty(deciding);
            if (deciding == "$ref" && part.Root.TryRefer(rule, out SchemaPart target, out _))
                open.Push(target);
            else if (deciding is "anyOf" or "oneOf" && rule.ValueKind == JsonValueKind.Array)
            {
                int index = 0;
                foreach (JsonElement branch in rule.EnumerateArray())
                    open.Push(new SchemaPart(part.Root, branch, $"{place}/{deciding}/{index++}"));
            }
            else if (deciding == "const")
                NoteValues([rule], types);
            else if (deciding == "enum" && rule.ValueKind == JsonValueKind.Array)
                NoteValues(rule.EnumerateArray(), types);
            else if (types.Length == 0)
                _takesAnyText = _takesOthers = true;
            else
            {
                _takesOthers |= Array.Exists(types, type => type is not ("string" or "null"));
                if (types.Contains("string"))
                    problem = NoteText(schema, place) ?? problem;
            }
        }

        return problem;
    }

    private void NoteValues(IEnumerable<JsonElement> values, string[] types)
    {
        foreach (JsonElement value in values)
        {
            if (types.Length > 0 && !Array.Exists(types, type => JsonSchemaGrammar.IsOf(value, type)))
                continue;
            if (value.ValueKind == JsonValueKind.String)
                _texts.Add(value.GetString()!);
            else
                _takesOthers |= value.ValueKind != JsonValueKind.Null;
        }
    }

    private ArgumentException? NoteText(JsonElement schema, string place)
    {
        if (
            schema.TryGetProperty("format", out JsonElement format)
            && format.ValueKind == JsonValueKind.String
            && new JsonRules().PlainFormat(format.GetString()!) is not null
        )
            _formats.Add(format.GetString()!);
        else
            _takesAnyText = true;
        string? length = Array.Find(["minLength", "maxLength"], keyword => schema.TryGetProperty(keyword, out _));
        return length is null
            ? null
            : JsonSchemaGrammar.Refuse(JsonSchemaGrammar.Below(place, length), "cannot be kept by a text without quotes");
    }

    private ArgumentException? FindProblem()
    {
        try
        {
            // Alone first, because what was added to the rules of the others cannot be taken back.
            JsonSchemaGrammar.Create(_part, MaxLevels);
        }
        catch (ArgumentException e)
        {
            return e;
        }

        if (_texts.Count + _formats.Count == 0)
            return null;
        if (_takesAnyText || _takesOthers)
            return JsonSchemaGrammar.Refuse(
                _part.Place,
                "allows certain texts beside other values, which cannot be told apart without quotes"
            );
        return _texts.Any(text => !IsReadBack(text))
            ? JsonSchemaGrammar.Refuse(_part.Place, "allows a text that holds the end of a value")
            : null;
    }

    private static bool IsReadBack(string text) =>
        text.Length == 0 || $"\n{text}{End}".IndexOf(End, StringComparison.Ordinal) == text.Length + 1;
}
