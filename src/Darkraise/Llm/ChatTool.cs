using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Llm.Schemas;

namespace Darkraise.Llm;

/// <summary>A function of the program that a model can call.</summary>
public sealed class ChatTool
{
    /// <summary>A tool with a schema of its own, for arguments that have no type.</summary>
    /// <param name="name">1 to 64 ASCII letters, digits, underscores or hyphens.</param>
    /// <param name="description">What it does and when to call it, written for the model.</param>
    /// <param name="inputSchema">The JSON Schema of the arguments, with an object at its root.</param>
    /// <param name="handler">
    /// Runs the tool with the arguments as the model wrote them. <see cref="ChatSession"/> calls it on a thread of the pool.
    /// </param>
    /// <exception cref="ArgumentException">The name or the root of the schema is not as described.</exception>
    public ChatTool(
        string name,
        string description,
        JsonObject inputSchema,
        Func<JsonElement, CancellationToken, Task<ToolOutput>> handler
    )
        : this(name, description, inputSchema, handler, isStrict: false) { }

    private ChatTool(
        string name,
        string description,
        JsonObject inputSchema,
        Func<JsonElement, CancellationToken, Task<ToolOutput>> handler,
        bool isStrict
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
        IsStrict = isStrict;
    }

    /// <summary>The name.</summary>
    public string Name { get; }

    /// <summary>What it does.</summary>
    public string Description { get; }

    /// <summary>The JSON Schema of the arguments.</summary>
    public JsonObject InputSchema { get; }

    /// <summary>Whether the provider is asked to hold the arguments to the schema, where it can.</summary>
    public bool IsStrict { get; }

    internal Func<JsonElement, CancellationToken, Task<ToolOutput>> Handler { get; }

    /// <summary>A tool whose arguments are a <typeparamref name="TArguments"/> and whose result is text.</summary>
    /// <param name="name">1 to 64 ASCII letters, digits, underscores or hyphens.</param>
    /// <param name="description">What it does and when to call it, written for the model.</param>
    /// <param name="argumentsType">The type's metadata from a source-generated <c>JsonSerializerContext</c>.</param>
    /// <param name="handler">
    /// Runs the tool. <see cref="ChatSession"/> calls it on a thread of the pool, and the model reads the message of an exception it
    /// throws.
    /// </param>
    /// <param name="isStrict">
    /// Whether the provider is asked to hold the arguments to the schema. Anthropic takes only so many strict tools, optional members
    /// and unions in one request (20, 24 and 16 for its models up to 5.5), so a request with more of them needs some tools that are not
    /// strict. The arguments are checked against the schema either way.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The name is not as described, or the type has no schema that providers take: it is recursive or holds a dictionary.
    /// </exception>
    public static ChatTool Create<TArguments>(
        string name,
        string description,
        JsonTypeInfo<TArguments> argumentsType,
        Func<TArguments, CancellationToken, Task<string>> handler,
        bool isStrict = true
    )
    {
        ArgumentNullException.ThrowIfNull(handler);
        return CreateTyped(
            name,
            description,
            argumentsType,
            handler,
            text => text is null ? ToolOutput.NoResult : ToolOutput.FromText(text),
            isStrict
        );
    }

    /// <summary>A tool whose arguments and result have types; the model reads the result as JSON.</summary>
    /// <param name="name">1 to 64 ASCII letters, digits, underscores or hyphens.</param>
    /// <param name="description">What it does and when to call it, written for the model.</param>
    /// <param name="argumentsType">The metadata of the arguments from a source-generated <c>JsonSerializerContext</c>.</param>
    /// <param name="resultType">The metadata of the result.</param>
    /// <param name="handler">
    /// Runs the tool. <see cref="ChatSession"/> calls it on a thread of the pool, and the model reads the message of an exception it
    /// throws.
    /// </param>
    /// <param name="isStrict">
    /// Whether the provider is asked to hold the arguments to the schema. Anthropic takes only so many strict tools, optional members
    /// and unions in one request (20, 24 and 16 for its models up to 5.5), so a request with more of them needs some tools that are not
    /// strict. The arguments are checked against the schema either way.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The name is not as described, or the type of the arguments has no schema that providers take: it is recursive or holds a
    /// dictionary.
    /// </exception>
    public static ChatTool Create<TArguments, TResult>(
        string name,
        string description,
        JsonTypeInfo<TArguments> argumentsType,
        JsonTypeInfo<TResult> resultType,
        Func<TArguments, CancellationToken, Task<TResult>> handler,
        bool isStrict = true
    )
    {
        ArgumentNullException.ThrowIfNull(resultType);
        ArgumentNullException.ThrowIfNull(handler);
        return CreateTyped(
            name,
            description,
            argumentsType,
            handler,
            result => ToolOutput.FromText(ToJson(result, resultType)),
            isStrict
        );
    }

    private static ChatTool CreateTyped<TArguments, TResult>(
        string name,
        string description,
        JsonTypeInfo<TArguments> argumentsType,
        Func<TArguments, CancellationToken, Task<TResult>> handler,
        Func<TResult, ToolOutput> write,
        bool isStrict
    )
    {
        ArgumentNullException.ThrowIfNull(argumentsType);
        return new ChatTool(name, description, JsonSchemas.For(argumentsType), RunAsync, isStrict);

        async Task<ToolOutput> RunAsync(JsonElement json, CancellationToken cancellationToken)
        {
            if (JsonSchemas.Read(json, argumentsType, out var arguments) is { } problem)
                return ToolOutput.FromError($"The arguments do not fit the schema: {problem}");
            return write(await handler(arguments!, cancellationToken).ConfigureAwait(false));
        }
    }

    // The default encoder writes other scripts as \uXXXX, which costs the model several tokens for each letter.
    private static string ToJson<TResult>(TResult result, JsonTypeInfo<TResult> resultType)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            JsonSerializer.Serialize(writer, result, resultType);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
