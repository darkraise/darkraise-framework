using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Net.Mcp;

/// <summary>How a Model Context Protocol server identifies itself.</summary>
/// <param name="Name">The programmatic name of the server.</param>
/// <param name="Version">The version of the server software.</param>
public sealed record McpServerInfo(string Name, string Version)
{
    /// <summary>The optional name shown to people.</summary>
    public string? Title { get; init; }

    /// <summary>Optional guidance for the model on how to use the server.</summary>
    public string? Instructions { get; init; }
}

/// <summary>One block of a tool result: text or an image.</summary>
public sealed class McpContent
{
    private McpContent(string type, string? text, ReadOnlyMemory<byte> data, string? mimeType)
    {
        Type = type;
        TextValue = text;
        Data = data;
        MimeType = mimeType;
    }

    /// <summary>The content type on the wire: <c>text</c> or <c>image</c>.</summary>
    public string Type { get; }

    /// <summary>The text of a text block; <see langword="null"/> for an image.</summary>
    public string? TextValue { get; }

    /// <summary>The bytes of an image block, sent as base64; empty for text.</summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>The media type of an image block; <see langword="null"/> for text.</summary>
    public string? MimeType { get; }

    /// <summary>Creates a text block.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The block.</returns>
    public static McpContent Text(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new McpContent("text", text, default, null);
    }

    /// <summary>Creates an image block.</summary>
    /// <param name="data">The encoded image file.</param>
    /// <param name="mimeType">The media type, such as <c>image/png</c>.</param>
    /// <returns>The block.</returns>
    public static McpContent Image(ReadOnlyMemory<byte> data, string mimeType)
    {
        ArgumentException.ThrowIfNullOrEmpty(mimeType);
        return new McpContent("image", null, data, mimeType);
    }

    internal JsonObject ToJson() =>
        TextValue is not null
            ? new JsonObject { ["type"] = Type, ["text"] = TextValue }
            : new JsonObject
            {
                ["type"] = Type,
                ["data"] = Convert.ToBase64String(Data.Span),
                ["mimeType"] = MimeType,
            };
}

/// <summary>What a tool returns.</summary>
public sealed class McpToolResult
{
    /// <summary>The content blocks shown to the model.</summary>
    public IReadOnlyList<McpContent> Content { get; init; } = [];

    /// <summary>Whether the tool failed. A failure is a result the model can read and react to, not a protocol error.</summary>
    public bool IsError { get; init; }

    /// <summary>The optional machine-readable result, sent as <c>structuredContent</c>.</summary>
    public JsonNode? StructuredContent { get; init; }

    /// <summary>Creates a result with one text block.</summary>
    /// <param name="text">The text.</param>
    /// <param name="isError">Whether the result reports a failure.</param>
    /// <returns>The result.</returns>
    public static McpToolResult FromText(string text, bool isError = false) =>
        new() { Content = [McpContent.Text(text)], IsError = isError };

    /// <summary>
    /// Creates a result whose text block is the JSON of <paramref name="value"/>. When the value is an object it is also
    /// the <see cref="StructuredContent"/>.
    /// </summary>
    /// <param name="value">The JSON value; <see langword="null"/> is the JSON <c>null</c>.</param>
    /// <returns>The result.</returns>
    public static McpToolResult FromJson(JsonNode? value) =>
        new() { Content = [McpContent.Text(Serialize(value))], StructuredContent = value as JsonObject };

    private static string Serialize(JsonNode? value)
    {
        if (value is null)
            return "null";
        var buffer = new ArrayBufferWriter<byte>(256);
        using (
            var writer = new Utf8JsonWriter(
                buffer,
                new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }
            )
        )
            value.WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}

/// <summary>What a tool handler is given about the call it serves.</summary>
public sealed class McpToolContext
{
    private readonly JsonRpcConnection? _connection;
    private readonly JsonNode? _progressToken;
    private volatile bool _completed;

    internal McpToolContext(JsonRpcConnection? connection, JsonNode? progressToken, CancellationToken cancellationToken)
    {
        _connection = connection;
        _progressToken = progressToken;
        CancellationToken = cancellationToken;
    }

    /// <summary>Cancelled when the client cancels the call or the server stops.</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>
    /// Sends a <c>notifications/progress</c> message. It does nothing when the call carried no progress token or has
    /// already finished.
    /// </summary>
    /// <param name="progress">The progress so far. It must increase with each report.</param>
    /// <param name="total">The total, when known.</param>
    /// <param name="message">A short description of the current step.</param>
    /// <returns>A task that completes when the notification is flushed.</returns>
    public Task ReportProgressAsync(double progress, double? total = null, string? message = null)
    {
        if (_connection is null || _progressToken is null || _completed)
            return Task.CompletedTask;
        var parameters = new JsonObject { ["progressToken"] = _progressToken.DeepClone(), ["progress"] = progress };
        if (total is not null)
            parameters["total"] = total.Value;
        if (message is not null)
            parameters["message"] = message;
        return _connection.SendNotificationAsync("notifications/progress", parameters, CancellationToken);
    }

    internal void Complete() => _completed = true;
}

/// <summary>A tool a server offers.</summary>
/// <param name="Name">The unique name: 1 to 64 ASCII letters, digits, underscores or hyphens.</param>
/// <param name="Description">What the tool does, written for the model.</param>
/// <param name="InputSchema">The JSON Schema of the arguments object.</param>
/// <param name="Handler">
/// Runs the tool with the arguments object (empty when the call has none). An exception it throws becomes a result with
/// <see cref="McpToolResult.IsError"/> set and the exception message as text.
/// </param>
public sealed record McpTool(
    string Name,
    string Description,
    JsonObject InputSchema,
    Func<JsonObject, McpToolContext, Task<McpToolResult>> Handler
)
{
    /// <summary>The optional name shown to people.</summary>
    public string? Title { get; init; }

    /// <summary>Whether the tool leaves its environment unchanged; sent as <c>annotations.readOnlyHint</c>.</summary>
    public bool ReadOnly { get; init; }
}
