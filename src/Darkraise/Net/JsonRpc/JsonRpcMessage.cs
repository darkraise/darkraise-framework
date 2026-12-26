using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Net.JsonRpc;

/// <summary>What an incoming message is to the connection.</summary>
internal enum JsonRpcMessageKind
{
    /// <summary>A request, which is answered.</summary>
    Request,

    /// <summary>A notification, which is not.</summary>
    Notification,

    /// <summary>The answer to a request of this side.</summary>
    Response,

    /// <summary>An answer without a usable id or version. It names no request, and an answer is not answered.</summary>
    Ignored,

    /// <summary>A message that is no valid request, which is answered with an error.</summary>
    Rejected,
}

/// <summary>One incoming message, checked and taken apart. Reading it needs no connection and has no side effect.</summary>
/// <param name="Kind">What the message is.</param>
/// <param name="Id">The id of a request, of a response, or of a rejected message whose id was valid.</param>
/// <param name="Key">The id as a dictionary key; see <see cref="KeyOf"/>.</param>
/// <param name="Method">The method of a request or a notification.</param>
/// <param name="Body">The <c>params</c> member of a request or a notification, or the whole object of a response.</param>
/// <param name="ErrorCode">The code a rejected message is answered with.</param>
/// <param name="Reason">The text a rejected message is answered with.</param>
internal readonly record struct JsonRpcMessage(
    JsonRpcMessageKind Kind,
    JsonNode? Id,
    string? Key,
    string? Method,
    JsonNode? Body,
    int ErrorCode,
    string? Reason
)
{
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowDuplicateProperties = false };

    /// <summary>Reads one message. It throws for no input: what is no message comes back as rejected.</summary>
    /// <param name="payload">The bytes of the message without its framing. They are not referenced afterwards.</param>
    /// <returns>The message.</returns>
    public static JsonRpcMessage Read(ReadOnlySpan<byte> payload)
    {
        try
        {
            return JsonNode.Parse(payload, documentOptions: DocumentOptions) switch
            {
                JsonObject message => ReadObject(message),
                JsonArray => Rejected(null, JsonRpcErrorCodes.InvalidRequest, "Batch requests are not supported"),
                _ => Rejected(null, JsonRpcErrorCodes.InvalidRequest, "Invalid Request"),
            };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Text is decoded only when it is asked for. A lone surrogate or broken UTF-8 is an InvalidOperationException then.
            return Rejected(null, JsonRpcErrorCodes.ParseError, "Parse error");
        }
    }

    /// <summary>Makes the message that stands for an error reply.</summary>
    /// <param name="id">The id to answer, or <see langword="null"/> when none could be read.</param>
    /// <param name="code">The error code.</param>
    /// <param name="reason">The error message.</param>
    /// <returns>The message.</returns>
    public static JsonRpcMessage Rejected(JsonNode? id, int code, string reason) =>
        new(JsonRpcMessageKind.Rejected, id, KeyOf(id), null, null, code, reason);

    /// <summary>The dictionary key of a request id, or null when the id is neither a string nor a number.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The key. The id <c>1</c> and the id <c>"1"</c> have different ones.</returns>
    public static string? KeyOf(JsonNode? id) =>
        id?.GetValueKind() switch
        {
            JsonValueKind.String => "s" + id.GetValue<string>(),
            JsonValueKind.Number => "n" + id.ToJsonString(),
            _ => null,
        };

    private static JsonRpcMessage ReadObject(JsonObject message)
    {
        var hasId = message.TryGetPropertyValue("id", out var id);
        var key = KeyOf(id);
        var method = StringOf(message["method"]);
        var versionOk = StringOf(message["jsonrpc"]) == "2.0";

        if (method is null && (message.ContainsKey("result") || message.ContainsKey("error")))
        {
            return versionOk && key is not null
                ? new JsonRpcMessage(JsonRpcMessageKind.Response, id, key, null, message, 0, null)
                : new JsonRpcMessage(JsonRpcMessageKind.Ignored, null, null, null, null, 0, null);
        }

        if (!versionOk || method is null || (hasId && key is null))
            return Rejected(key is null ? null : id, JsonRpcErrorCodes.InvalidRequest, "Invalid Request");

        // Handlers get both nodes and may put them into objects of their own, so neither keeps a parent.
        var parameters = message["params"];
        message.Remove("params");
        message.Remove("id");
        return hasId
            ? new JsonRpcMessage(JsonRpcMessageKind.Request, id, key, method, parameters, 0, null)
            : new JsonRpcMessage(JsonRpcMessageKind.Notification, null, null, method, parameters, 0, null);
    }

    private static string? StringOf(JsonNode? node) =>
        node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;
}
