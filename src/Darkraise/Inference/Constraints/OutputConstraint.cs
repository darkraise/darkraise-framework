using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Darkraise.Inference.Constraints;

/// <summary>
/// What an answer must look like, whatever the model would rather write. It holds for a complete answer: one that the limit of
/// tokens cuts is no valid JSON. Thread-safe; keep one that is used again, because it remembers what it allows.
/// </summary>
public sealed class OutputConstraint
{
    private readonly Grammar _grammar;
    private readonly ConditionalWeakTable<TokenTrie, GrammarStates> _states = [];

    internal OutputConstraint(Grammar grammar) => _grammar = grammar;

    /// <summary>Any JSON object or list, at most 64 levels deep. A model can still give two members of an object one name.</summary>
    public static OutputConstraint Json { get; } = new(JsonSchemaGrammar.CreateForAnything());

    /// <summary>
    /// JSON that fits a schema. Members come in the order of <c>properties</c>, and an object has no others unless
    /// <c>additionalProperties</c> or a missing <c>properties</c> allows them.
    /// </summary>
    /// <param name="schema">
    /// A JSON Schema of <c>type</c>, <c>properties</c>, <c>required</c>, <c>additionalProperties</c>, <c>items</c>,
    /// <c>minItems</c>, <c>maxItems</c>, <c>enum</c>, <c>const</c>, <c>anyOf</c>, <c>oneOf</c> (read as <c>anyOf</c>),
    /// <c>$ref</c> within the schema, <c>$defs</c>, <c>minLength</c>, <c>maxLength</c>, <c>minimum</c> and <c>maximum</c> of whole
    /// numbers, <c>format</c> with <c>date-time</c>, <c>date</c>, <c>time</c> (without an offset) or <c>uuid</c>,
    /// <c>description</c> and <c>title</c>.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The schema uses a keyword that is not supported, which the message names with its place, it has two members of one name or
    /// half a pair of surrogates, it is too large, or nothing fits it.
    /// </exception>
    public static OutputConstraint FromJsonSchema(JsonObject schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return new OutputConstraint(JsonSchemaGrammar.Create(schema));
    }

    /// <summary>Begins an answer of the model that the vocabulary belongs to.</summary>
    internal GrammarMatcher Match(TokenTrie tokens) =>
        new(_states.GetValue(tokens, tokens => new GrammarStates(_grammar, tokens)));
}
