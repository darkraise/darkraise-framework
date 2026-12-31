using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Llm;

/// <summary>A function of the program that a model can call.</summary>
public sealed class ChatTool
{
    /// <summary>A tool with a schema of its own, for arguments that have no type.</summary>
    /// <param name="name">1 to 64 ASCII letters, digits, underscores or hyphens.</param>
    /// <param name="description">What it does and when to call it, written for the model.</param>
    /// <param name="inputSchema">The JSON Schema of the arguments, with an object at its root.</param>
    /// <param name="handler">Runs the tool with the arguments as the model wrote them.</param>
    /// <exception cref="ArgumentException">The name or the root of the schema is not as described.</exception>
    public ChatTool(
        string name,
        string description,
        JsonObject inputSchema,
        Func<JsonElement, CancellationToken, Task<ToolOutput>> handler
    )
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(inputSchema);
        ArgumentNullException.ThrowIfNull(handler);
        if (!ChatRequests.IsIdentifier(name))
            throw new ArgumentException($"The tool name '{name}' does not match ^[a-zA-Z0-9_-]{{1,64}}$.", nameof(name));
        if (!JsonNode.DeepEquals(inputSchema["type"], "object"))
            throw new ArgumentException($"The schema of the tool '{name}' has no object at its root.", nameof(inputSchema));
        Name = name;
        Description = description;
        InputSchema = inputSchema;
        Handler = handler;
    }

    /// <summary>The name.</summary>
    public string Name { get; }

    /// <summary>What it does.</summary>
    public string Description { get; }

    /// <summary>The JSON Schema of the arguments.</summary>
    public JsonObject InputSchema { get; }

    /// <summary>Whether the provider is asked to hold the arguments to the schema, where it can; true for a tool made from a type.</summary>
    public bool IsStrict { get; }

    internal Func<JsonElement, CancellationToken, Task<ToolOutput>> Handler { get; }
}
