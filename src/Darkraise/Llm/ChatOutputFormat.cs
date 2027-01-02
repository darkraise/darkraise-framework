using System.Text.Json.Nodes;

namespace Darkraise.Llm;

/// <summary>The JSON an answer has to be.</summary>
/// <param name="Name">A name for the provider: 1 to 64 ASCII letters, digits, underscores or hyphens.</param>
/// <param name="Schema">The JSON Schema, with an object at its root.</param>
public sealed record ChatOutputFormat(string Name, JsonObject Schema);
